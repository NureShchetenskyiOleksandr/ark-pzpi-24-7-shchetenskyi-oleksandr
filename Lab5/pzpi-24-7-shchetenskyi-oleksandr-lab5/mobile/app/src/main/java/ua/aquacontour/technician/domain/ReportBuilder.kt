package ua.aquacontour.technician.domain

import ua.aquacontour.technician.data.ChecklistItemDto
import ua.aquacontour.technician.data.MeasurementDto
import ua.aquacontour.technician.data.ServiceReportRequest
import java.time.Instant
import java.util.UUID

/** Рядок ручного вимірювання у формі акта. */
data class MeasurementDraft(
    val quantity: Quantity = Quantity.Ph,
    val name: String = "",       // для Custom
    val value: String = "",
    val customUnit: String = "", // для Custom
)

sealed interface BuildResult {
    data class Ok(val request: ServiceReportRequest) : BuildResult
    data class Invalid(val problem: Problem, val row: Int = -1) : BuildResult
}

enum class Problem { EmptyReport, BadNumber, MissingName, MissingUnit }

/** Складає акт для сервера з даних форми; перевіряє те, що сервер відхилив би. */
object ReportBuilder {
    fun build(
        checklist: List<Pair<String, Boolean>>,
        measurements: List<MeasurementDraft>,
        notes: String,
        system: UnitSystem,
        quantityName: (Quantity) -> String,
        now: Instant = Instant.now(),
        id: String = UUID.randomUUID().toString(),
    ): BuildResult {
        val filled = measurements.filter { it.value.isNotBlank() || it.name.isNotBlank() }
        val dtos = mutableListOf<MeasurementDto>()
        for ((index, draft) in filled.withIndex()) {
            val value = draft.value.trim().replace(',', '.').toDoubleOrNull()
            if (value == null || !value.isFinite()) return BuildResult.Invalid(Problem.BadNumber, index)
            if (draft.quantity == Quantity.Custom) {
                if (draft.name.isBlank()) return BuildResult.Invalid(Problem.MissingName, index)
                if (draft.customUnit.isBlank()) return BuildResult.Invalid(Problem.MissingUnit, index)
                dtos += MeasurementDto(draft.name.trim(), value, draft.customUnit.trim())
            } else {
                val metric = draft.quantity.toMetric(value, system)
                // Безрозмірні величини (pH) сервер усе одно вимагає з одиницею.
                val unit = draft.quantity.metricUnit.ifEmpty { "pH" }
                dtos += MeasurementDto(quantityName(draft.quantity), Math.round(metric * 1000) / 1000.0, unit)
            }
        }
        if (checklist.none { it.second } && dtos.isEmpty() && notes.isBlank()) {
            return BuildResult.Invalid(Problem.EmptyReport)
        }
        return BuildResult.Ok(
            ServiceReportRequest(
                clientRequestId = id,
                notes = notes.trim(),
                performedAt = now.toString(),
                checklist = checklist.map { ChecklistItemDto(it.first, it.second) },
                measurements = dtos,
            ),
        )
    }
}
