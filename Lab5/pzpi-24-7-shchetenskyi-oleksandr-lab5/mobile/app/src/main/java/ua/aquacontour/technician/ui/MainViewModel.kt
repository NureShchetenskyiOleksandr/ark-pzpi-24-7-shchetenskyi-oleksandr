package ua.aquacontour.technician.ui

import android.app.Application
import androidx.annotation.StringRes
import androidx.lifecycle.AndroidViewModel
import androidx.lifecycle.viewModelScope
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.launch
import ua.aquacontour.technician.App
import ua.aquacontour.technician.R
import ua.aquacontour.technician.ble.BleServiceClient
import ua.aquacontour.technician.data.ApiResult
import ua.aquacontour.technician.data.CachedObject
import ua.aquacontour.technician.data.CachedTask
import ua.aquacontour.technician.data.PendingPhoto
import ua.aquacontour.technician.data.PendingReport
import ua.aquacontour.technician.data.ServiceReportRequest
import ua.aquacontour.technician.sync.SyncWorker
import java.io.File

/** Повідомлення користувачеві: ресурс рядка й аргументи, щоб текст відповідав обраній мові. */
data class Msg(@StringRes val res: Int, val args: List<Any> = emptyList())

data class TaskItem(val task: CachedTask, val obj: CachedObject?)

class MainViewModel(application: Application) : AndroidViewModel(application) {
    private val repository = (application as App).repository
    val ble = BleServiceClient(application)

    private val _loggedIn = MutableStateFlow(repository.loggedIn)
    val loggedIn: StateFlow<Boolean> = _loggedIn.asStateFlow()
    private val _busy = MutableStateFlow(false)
    val busy: StateFlow<Boolean> = _busy.asStateFlow()
    private val _message = MutableStateFlow<Msg?>(null)
    val message: StateFlow<Msg?> = _message.asStateFlow()

    /** Об'єкт, знайдений за QR-кодом: фільтрує список завдань. */
    private val _selectedObject = MutableStateFlow<String?>(null)
    val selectedObject: StateFlow<String?> = _selectedObject.asStateFlow()
    private val _openTask = MutableStateFlow<String?>(null)
    val openTask: StateFlow<String?> = _openTask.asStateFlow()

    val objects: StateFlow<List<CachedObject>> =
        repository.objects.stateIn(viewModelScope, SharingStarted.Eagerly, emptyList())
    val tasks: StateFlow<List<TaskItem>> = combine(repository.tasks, repository.objects, _selectedObject) { t, o, selected ->
        t.filter { it.status != "Closed" && it.status != "Done" && (selected == null || it.objectId == selected) }
            .map { task -> TaskItem(task, o.firstOrNull { it.id == task.objectId }) }
    }.stateIn(viewModelScope, SharingStarted.Eagerly, emptyList())
    val pendingCount: StateFlow<Int> =
        repository.pendingCount.stateIn(viewModelScope, SharingStarted.Eagerly, 0)
    val failedReports: StateFlow<List<PendingReport>> = combine(repository.pendingReports) { it[0].filter { r -> r.error != null } }
        .stateIn(viewModelScope, SharingStarted.Eagerly, emptyList())
    val pendingPhotos: StateFlow<List<PendingPhoto>> =
        repository.pendingPhotos.stateIn(viewModelScope, SharingStarted.Eagerly, emptyList())

    val prefs get() = repository.prefs

    init {
        // Довідники оновлюються під час запуску, а не лише після входу.
        if (repository.loggedIn) refresh()
    }

    fun consumeMessage() { _message.value = null }

    fun login(email: String, password: String, onError: (String) -> Unit) {
        viewModelScope.launch {
            _busy.value = true
            when (val result = repository.login(email, password)) {
                is ApiResult.Ok -> _loggedIn.value = true
                is ApiResult.Failed -> onError(result.message)
                is ApiResult.Network -> onError("")
            }
            _busy.value = false
        }
    }

    fun logout() {
        viewModelScope.launch {
            repository.logout()
            _loggedIn.value = false
            _selectedObject.value = null
            _openTask.value = null
        }
    }

    fun refresh() {
        viewModelScope.launch {
            if (repository.refresh() is ApiResult.Failed && !repository.loggedIn) _loggedIn.value = false
        }
    }

    fun sync() {
        viewModelScope.launch {
            _busy.value = true
            val summary = repository.syncAll()
            _message.value = if (summary.network && summary.left > 0) Msg(R.string.sync_offline)
            else Msg(R.string.sync_result, listOf(summary.reportsSent, summary.photosSent, summary.left))
            if (!repository.loggedIn) _loggedIn.value = false
            _busy.value = false
        }
    }

    fun onQr(value: String, onDone: (Boolean) -> Unit) {
        viewModelScope.launch {
            val found = repository.findObjectByQr(value)
            if (found != null) {
                _selectedObject.value = found.id
                _message.value = Msg(R.string.object_found, listOf(found.name))
            } else {
                _message.value = Msg(R.string.object_not_found)
            }
            onDone(found != null)
        }
    }

    fun clearObjectFilter() { _selectedObject.value = null }
    fun open(taskId: String?) { _openTask.value = taskId }

    fun saveReport(taskId: String, request: ServiceReportRequest) {
        viewModelScope.launch {
            repository.queueReport(taskId, request)
            _message.value = Msg(R.string.report_saved)
            _openTask.value = null
            SyncWorker.enqueueNow(getApplication())
        }
    }

    /** Скільки фото зроблено для завдань (надіслані з черги зникають, тому рахуємо окремо). */
    private val _takenPhotos = MutableStateFlow<Map<String, Int>>(emptyMap())
    val takenPhotos: StateFlow<Map<String, Int>> = _takenPhotos.asStateFlow()

    fun addPhoto(taskId: String, file: File) {
        _takenPhotos.value = _takenPhotos.value + (taskId to (_takenPhotos.value[taskId] ?: 0) + 1)
        viewModelScope.launch {
            repository.queuePhoto(taskId, file)
            file.delete()
            SyncWorker.enqueueNow(getApplication())
        }
    }

    fun discardReport(id: String) { viewModelScope.launch { repository.discardReport(id) } }
    fun discardPhoto(id: String) { viewModelScope.launch { repository.discardPhoto(id) } }

    override fun onCleared() {
        ble.disconnect()
    }
}
