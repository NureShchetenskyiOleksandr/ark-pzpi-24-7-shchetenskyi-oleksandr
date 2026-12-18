package ua.aquacontour.technician.data

import kotlinx.serialization.Serializable

@Serializable
data class LoginRequest(val email: String, val password: String)

@Serializable
data class TokenResponse(val accessToken: String)

@Serializable
data class WaterObjectDto(
    val id: String,
    val name: String,
    val type: String = "Pool",
    val address: String = "",
    val timeZone: String = "UTC",
    val unitSystem: String = "Metric",
    val qrCode: String = "",
)

@Serializable
data class ServiceTaskDto(
    val id: String,
    val waterObjectId: String,
    val title: String = "",
    val status: String = "Planned",
    val dueDate: String = "",
    val assigneeId: String? = null,
)

@Serializable
data class ChecklistItemDto(val item: String, val isDone: Boolean)

@Serializable
data class MeasurementDto(val parameter: String, val value: Double, val unit: String)

@Serializable
data class ServiceReportRequest(
    val clientRequestId: String,
    val notes: String,
    val performedAt: String,
    val checklist: List<ChecklistItemDto>,
    val measurements: List<MeasurementDto>,
)

@Serializable
data class PhotoUploadRequest(
    val clientPhotoId: String,
    val contentType: String,
    val takenAt: String,
    val dataBase64: String,
)
