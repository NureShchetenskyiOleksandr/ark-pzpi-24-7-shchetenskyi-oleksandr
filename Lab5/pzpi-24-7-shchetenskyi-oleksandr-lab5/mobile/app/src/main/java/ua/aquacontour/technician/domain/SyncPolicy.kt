package ua.aquacontour.technician.domain

/** Що робити з елементом черги після відповіді сервера. */
enum class SyncAction { Done, RetryLater, KeepWithError }

object SyncPolicy {
    /**
     * 2xx і 409 для акта вважаються доставленими (повторне надсилання з тим самим
     * ідентифікатором сервер визнає дублікатом). Мережеві збої та 5xx повторюються,
     * решта помилок лишається в черзі з причиною, щоб технік не втратив дані мовчки.
     */
    fun classify(status: Int?): SyncAction = when {
        status == null || status == 0 -> SyncAction.RetryLater
        status in 200..299 -> SyncAction.Done
        status == 408 || status == 429 || status >= 500 -> SyncAction.RetryLater
        else -> SyncAction.KeepWithError
    }
}
