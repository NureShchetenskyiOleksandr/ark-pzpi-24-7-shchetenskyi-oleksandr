package ua.aquacontour.technician.data

import android.content.Context
import android.util.Base64
import androidx.room.withTransaction
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.combine
import ua.aquacontour.technician.domain.SyncAction
import ua.aquacontour.technician.domain.SyncPolicy
import java.io.File
import java.time.Instant
import java.util.UUID

/** Підсумок проходу синхронізації. */
data class SyncSummary(val reportsSent: Int, val photosSent: Int, val left: Int, val network: Boolean)

/** Налаштування, які переживають перезапуск (адреса сервера, токен, мова). */
class Preferences(context: Context) {
    private val prefs = context.getSharedPreferences("aquacontour", Context.MODE_PRIVATE)
    var serverUrl: String
        get() = prefs.getString("server", "https://10.0.2.2:8443") ?: ""
        set(value) = prefs.edit().putString("server", value.trim()).apply()
    var token: String?
        get() = prefs.getString("token", null)
        set(value) = prefs.edit().putString("token", value).apply()
    var allowSelfSigned: Boolean
        get() = prefs.getBoolean("selfSigned", false)
        set(value) = prefs.edit().putBoolean("selfSigned", value).apply()
}

class Repository(
    private val context: Context,
    private val db: AppDatabase,
    val prefs: Preferences,
) {
    private val dao = db.dao()
    private fun api() = ApiClient({ prefs.serverUrl }, { prefs.token }, prefs.allowSelfSigned)

    val objects: Flow<List<CachedObject>> = dao.observeObjects()
    val tasks: Flow<List<CachedTask>> = dao.observeTasks()
    val pendingReports: Flow<List<PendingReport>> = dao.observeReports()
    val pendingPhotos: Flow<List<PendingPhoto>> = dao.observePhotos()
    val pendingCount: Flow<Int> = combine(pendingReports, pendingPhotos) { r, p ->
        r.count { it.error == null } + p.count { it.error == null }
    }

    val loggedIn: Boolean get() = prefs.token != null

    suspend fun login(email: String, password: String): ApiResult<Unit> =
        when (val result = api().login(email, password)) {
            is ApiResult.Ok -> {
                prefs.token = result.value.accessToken
                refresh()
                ApiResult.Ok(Unit, result.status)
            }
            is ApiResult.Failed -> result
            is ApiResult.Network -> result
        }

    suspend fun logout() {
        prefs.token = null
        dao.clearObjects()
        dao.clearTasks()
        // Недоставлені акти не видаляються: після повторного входу вони будуть надіслані.
    }

    /** Оновлює довідники для роботи без мережі. */
    suspend fun refresh(): ApiResult<Unit> {
        val objects = api().objects()
        val tasks = api().tasks()
        if (objects is ApiResult.Ok && tasks is ApiResult.Ok) {
            // Однією транзакцією: екран не повинен бачити порожній список між очищенням і записом,
            // інакше відкрита форма акта закривається і введене втрачається.
            db.withTransaction {
                dao.clearObjects()
                dao.clearTasks()
                dao.putObjects(objects.value.map {
                    CachedObject(it.id, it.name, it.address, it.timeZone, it.unitSystem, it.qrCode)
                })
                dao.putTasks(tasks.value.map {
                    CachedTask(it.id, it.waterObjectId, it.title, it.status, it.dueDate)
                })
            }
            return ApiResult.Ok(Unit, 200)
        }
        if (objects is ApiResult.Failed && objects.status == 401) {
            prefs.token = null
        }
        return (objects as? ApiResult.Failed) ?: (tasks as? ApiResult.Failed)
            ?: ApiResult.Network("offline")
    }

    suspend fun findObjectByQr(value: String): CachedObject? =
        dao.objects().firstOrNull { it.qrCode == value.trim() }

    suspend fun queueReport(taskId: String, request: ServiceReportRequest) {
        dao.putReport(
            PendingReport(
                request.clientRequestId, taskId, AppJson.encodeToString(ServiceReportRequest.serializer(), request),
                System.currentTimeMillis(),
            ),
        )
    }

    /** Копіює знімок у закрите сховище й ставить його в чергу надсилання. */
    suspend fun queuePhoto(taskId: String, source: File): String {
        val id = UUID.randomUUID().toString()
        val target = File(File(context.filesDir, "queue").apply { mkdirs() }, "$id.jpg")
        source.copyTo(target, overwrite = true)
        dao.putPhoto(PendingPhoto(id, taskId, target.absolutePath, System.currentTimeMillis()))
        return id
    }

    suspend fun discardReport(id: String) = dao.deleteReport(id)

    suspend fun discardPhoto(id: String) {
        dao.photos().firstOrNull { it.clientPhotoId == id }?.let { File(it.path).delete() }
        dao.deletePhoto(id)
    }

    /**
     * Надсилає чергу: спочатку акти, потім фотографії. Елемент, який сервер відхилив,
     * лишається з описом причини; мережеві збої та помилки сервера повторюються пізніше.
     */
    suspend fun syncAll(): SyncSummary {
        var reportsSent = 0
        var photosSent = 0
        var network = false

        for (report in dao.reports().filter { it.error == null }) {
            val result = api().submitReport(report.taskId, report.bodyJson)
            val status = when (result) {
                is ApiResult.Ok -> result.status
                is ApiResult.Failed -> result.status
                is ApiResult.Network -> null
            }
            // 409 для акта означає, що завдання вже має акт: дублікат або інший технік.
            val action = if (status == 409 && result is ApiResult.Failed) SyncAction.KeepWithError
            else SyncPolicy.classify(status)
            when (action) {
                SyncAction.Done -> { dao.deleteReport(report.clientRequestId); reportsSent++ }
                SyncAction.KeepWithError -> dao.putReport(report.copy(error = (result as? ApiResult.Failed)?.message ?: "error"))
                SyncAction.RetryLater -> { network = network || result is ApiResult.Network; if (result is ApiResult.Network) break }
            }
        }

        for (photo in dao.photos().filter { it.error == null }) {
            val file = File(photo.path)
            if (!file.exists()) { dao.deletePhoto(photo.clientPhotoId); continue }
            val request = PhotoUploadRequest(
                clientPhotoId = photo.clientPhotoId,
                contentType = "image/jpeg",
                takenAt = Instant.ofEpochMilli(photo.takenAt).toString(),
                dataBase64 = Base64.encodeToString(file.readBytes(), Base64.NO_WRAP),
            )
            val result = api().uploadPhoto(photo.taskId, request)
            val status = when (result) {
                is ApiResult.Ok -> result.status
                is ApiResult.Failed -> result.status
                is ApiResult.Network -> null
            }
            when (SyncPolicy.classify(status)) {
                SyncAction.Done -> { file.delete(); dao.deletePhoto(photo.clientPhotoId); photosSent++ }
                SyncAction.KeepWithError -> dao.putPhoto(photo.copy(error = (result as? ApiResult.Failed)?.message ?: "error"))
                SyncAction.RetryLater -> { if (result is ApiResult.Network) { network = true; break } }
            }
        }

        refresh()
        val left = dao.reports().count { it.error == null } + dao.photos().count { it.error == null }
        return SyncSummary(reportsSent, photosSent, left, network)
    }
}
