package ua.aquacontour.technician.data

import android.content.Context
import androidx.room.Dao
import androidx.room.Database
import androidx.room.Entity
import androidx.room.Insert
import androidx.room.OnConflictStrategy
import androidx.room.PrimaryKey
import androidx.room.Query
import androidx.room.Room
import androidx.room.RoomDatabase
import kotlinx.coroutines.flow.Flow

@Entity(tableName = "objects")
data class CachedObject(
    @PrimaryKey val id: String,
    val name: String,
    val address: String,
    val timeZone: String,
    val unitSystem: String,
    val qrCode: String,
)

@Entity(tableName = "tasks")
data class CachedTask(
    @PrimaryKey val id: String,
    val objectId: String,
    val title: String,
    val status: String,
    val dueDate: String,
)

/** Акт, який створено, але ще не доставлено серверу (зокрема створений без мережі). */
@Entity(tableName = "pending_reports")
data class PendingReport(
    @PrimaryKey val clientRequestId: String,
    val taskId: String,
    val bodyJson: String,
    val createdAt: Long,
    val error: String? = null,
)

/** Фотографія в черзі надсилання; файл лежить у закритому сховищі застосунку. */
@Entity(tableName = "pending_photos")
data class PendingPhoto(
    @PrimaryKey val clientPhotoId: String,
    val taskId: String,
    val path: String,
    val takenAt: Long,
    val error: String? = null,
)

@Dao
interface AppDao {
    @Query("SELECT * FROM objects ORDER BY name")
    fun observeObjects(): Flow<List<CachedObject>>

    @Query("SELECT * FROM objects")
    suspend fun objects(): List<CachedObject>

    @Query("SELECT * FROM tasks ORDER BY dueDate")
    fun observeTasks(): Flow<List<CachedTask>>

    @Insert(onConflict = OnConflictStrategy.REPLACE)
    suspend fun putObjects(items: List<CachedObject>)

    @Insert(onConflict = OnConflictStrategy.REPLACE)
    suspend fun putTasks(items: List<CachedTask>)

    @Query("DELETE FROM objects")
    suspend fun clearObjects()

    @Query("DELETE FROM tasks")
    suspend fun clearTasks()

    @Insert(onConflict = OnConflictStrategy.REPLACE)
    suspend fun putReport(report: PendingReport)

    @Query("SELECT * FROM pending_reports ORDER BY createdAt")
    suspend fun reports(): List<PendingReport>

    @Query("SELECT * FROM pending_reports ORDER BY createdAt")
    fun observeReports(): Flow<List<PendingReport>>

    @Query("DELETE FROM pending_reports WHERE clientRequestId = :id")
    suspend fun deleteReport(id: String)

    @Insert(onConflict = OnConflictStrategy.REPLACE)
    suspend fun putPhoto(photo: PendingPhoto)

    @Query("SELECT * FROM pending_photos ORDER BY takenAt")
    suspend fun photos(): List<PendingPhoto>

    @Query("SELECT * FROM pending_photos ORDER BY takenAt")
    fun observePhotos(): Flow<List<PendingPhoto>>

    @Query("DELETE FROM pending_photos WHERE clientPhotoId = :id")
    suspend fun deletePhoto(id: String)

    @Query("DELETE FROM pending_reports")
    suspend fun clearReports()

    @Query("DELETE FROM pending_photos")
    suspend fun clearPhotos()
}

@Database(
    entities = [CachedObject::class, CachedTask::class, PendingReport::class, PendingPhoto::class],
    version = 1,
    exportSchema = false,
)
abstract class AppDatabase : RoomDatabase() {
    abstract fun dao(): AppDao

    companion object {
        fun create(context: Context): AppDatabase =
            Room.databaseBuilder(context, AppDatabase::class.java, "aquacontour.db").build()
    }
}
