package ua.aquacontour.technician

import android.app.Application
import ua.aquacontour.technician.data.AppDatabase
import ua.aquacontour.technician.data.Preferences
import ua.aquacontour.technician.data.Repository
import ua.aquacontour.technician.sync.SyncWorker

class App : Application() {
    lateinit var repository: Repository
        private set

    override fun onCreate() {
        super.onCreate()
        repository = Repository(this, AppDatabase.create(this), Preferences(this))
        SyncWorker.schedulePeriodic(this)
    }
}
