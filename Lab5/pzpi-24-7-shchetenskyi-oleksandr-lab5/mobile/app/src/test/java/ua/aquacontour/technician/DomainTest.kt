package ua.aquacontour.technician

import kotlinx.serialization.encodeToString
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import ua.aquacontour.technician.data.AppJson
import ua.aquacontour.technician.data.ServiceReportRequest
import ua.aquacontour.technician.data.ServiceTaskDto
import ua.aquacontour.technician.data.WaterObjectDto
import ua.aquacontour.technician.domain.BuildResult
import ua.aquacontour.technician.domain.MeasurementDraft
import ua.aquacontour.technician.domain.Problem
import ua.aquacontour.technician.domain.Quantity
import ua.aquacontour.technician.domain.ReportBuilder
import ua.aquacontour.technician.domain.SyncAction
import ua.aquacontour.technician.domain.SyncPolicy
import ua.aquacontour.technician.domain.TimeFormat
import ua.aquacontour.technician.domain.UnitSystem
import ua.aquacontour.technician.ui.maskSecrets
import java.time.Instant
import java.util.Locale

class UnitsTest {
    @Test
    fun temperatureConvertsBetweenCelsiusAndFahrenheit() {
        assertEquals(98.6, Quantity.Temperature.fromMetric(37.0, UnitSystem.Imperial), 1e-9)
        assertEquals(37.0, Quantity.Temperature.toMetric(98.6, UnitSystem.Imperial), 1e-9)
        assertEquals(0.0, Quantity.Temperature.toMetric(32.0, UnitSystem.Imperial), 1e-9)
    }

    @Test
    fun lengthAndFlowUseInchAndUsGallon() {
        assertEquals(25.4, Quantity.Level.toMetric(10.0, UnitSystem.Imperial), 1e-9)
        assertEquals(3.785411784, Quantity.Flow.toMetric(1.0, UnitSystem.Imperial), 1e-9)
        assertEquals("in", Quantity.Level.unit(UnitSystem.Imperial))
        assertEquals("cm", Quantity.Level.unit(UnitSystem.Metric))
        assertEquals("gal/min", Quantity.Flow.unit(UnitSystem.Imperial))
    }

    @Test
    fun metricAndUnitlessValuesAreUnchanged() {
        assertEquals(7.4, Quantity.Ph.toMetric(7.4, UnitSystem.Imperial), 0.0)
        assertEquals(2.5, Quantity.Current.toMetric(2.5, UnitSystem.Imperial), 0.0)
        assertEquals(21.0, Quantity.Temperature.toMetric(21.0, UnitSystem.Metric), 0.0)
    }

    @Test
    fun roundTripKeepsValue() {
        for (q in listOf(Quantity.Temperature, Quantity.Level, Quantity.Flow)) {
            assertEquals(12.34, q.toMetric(q.fromMetric(12.34, UnitSystem.Imperial), UnitSystem.Imperial), 1e-9)
        }
    }

    @Test
    fun unitSystemParsingDefaultsToMetric() {
        assertEquals(UnitSystem.Imperial, UnitSystem.parse("Imperial"))
        assertEquals(UnitSystem.Metric, UnitSystem.parse("Metric"))
        assertEquals(UnitSystem.Metric, UnitSystem.parse(null))
    }
}

class TimeFormatTest {
    @Test
    fun timeIsShownInObjectsTimeZone() {
        val instant = Instant.parse("2026-12-15T10:00:00Z")
        val kyiv = TimeFormat.dateTime(instant, "Europe/Kyiv", Locale.forLanguageTag("uk"))
        val newYork = TimeFormat.dateTime(instant, "America/New_York", Locale.US)
        assertTrue(kyiv, kyiv.contains("12:00"))       // UTC+2 узимку
        assertTrue(newYork, newYork.contains("5:00"))  // UTC-5
    }

    @Test
    fun invalidZoneFallsBackToUtc() {
        val text = TimeFormat.dateTime(Instant.parse("2026-12-15T10:00:00Z"), "Not/AZone", Locale.US)
        assertTrue(text, text.contains("10:00"))
    }

    @Test
    fun serverTimestampsWithOffsetsAreParsed() {
        assertEquals(Instant.parse("2026-12-15T10:00:00Z"), TimeFormat.parseInstant("2026-12-15T12:00:00+02:00"))
        assertEquals(Instant.parse("2026-12-15T10:00:00.5Z"), TimeFormat.parseInstant("2026-12-15T10:00:00.5Z"))
        assertNull(TimeFormat.parseInstant("not a date"))
    }
}

class ReportBuilderTest {
    private val names = { q: Quantity -> q.name }
    private val checklist = listOf("a" to true, "b" to false)

    private fun build(
        measurements: List<MeasurementDraft> = emptyList(),
        notes: String = "",
        system: UnitSystem = UnitSystem.Metric,
        list: List<Pair<String, Boolean>> = checklist,
    ) = ReportBuilder.build(list, measurements, notes, system, names, Instant.parse("2026-12-15T10:00:00Z"), "id-1")

    @Test
    fun checklistAndIdAreCopiedIntoRequest() {
        val result = build() as BuildResult.Ok
        assertEquals("id-1", result.request.clientRequestId)
        assertEquals(listOf("a", "b"), result.request.checklist.map { it.item })
        assertEquals(listOf(true, false), result.request.checklist.map { it.isDone })
        assertEquals("2026-12-15T10:00:00Z", result.request.performedAt)
    }

    @Test
    fun emptyReportIsRejected() {
        val result = build(list = listOf("a" to false))
        assertEquals(Problem.EmptyReport, (result as BuildResult.Invalid).problem)
    }

    @Test
    fun commaDecimalIsAcceptedAndPhGetsUnit() {
        val result = build(listOf(MeasurementDraft(Quantity.Ph, value = "7,4"))) as BuildResult.Ok
        val m = result.request.measurements.single()
        assertEquals(7.4, m.value, 0.0)
        assertEquals("pH", m.unit)
    }

    @Test
    fun imperialEntriesAreSentInMetricUnits() {
        val result = build(
            listOf(MeasurementDraft(Quantity.Temperature, value = "98.6"), MeasurementDraft(Quantity.Level, value = "10")),
            system = UnitSystem.Imperial,
        ) as BuildResult.Ok
        assertEquals(37.0, result.request.measurements[0].value, 1e-6)
        assertEquals("°C", result.request.measurements[0].unit)
        assertEquals(25.4, result.request.measurements[1].value, 1e-6)
        assertEquals("cm", result.request.measurements[1].unit)
    }

    @Test
    fun badNumberAndMissingCustomFieldsAreReportedWithRow() {
        val bad = build(listOf(MeasurementDraft(Quantity.Ph, value = "7.4"), MeasurementDraft(Quantity.Flow, value = "abc")))
        assertEquals(Problem.BadNumber, (bad as BuildResult.Invalid).problem)
        assertEquals(1, bad.row)
        val noName = build(listOf(MeasurementDraft(Quantity.Custom, value = "1", customUnit = "mg")))
        assertEquals(Problem.MissingName, (noName as BuildResult.Invalid).problem)
        val noUnit = build(listOf(MeasurementDraft(Quantity.Custom, name = "Cl", value = "1")))
        assertEquals(Problem.MissingUnit, (noUnit as BuildResult.Invalid).problem)
    }

    @Test
    fun blankRowsAreIgnored() {
        val result = build(listOf(MeasurementDraft(), MeasurementDraft(Quantity.Ph, value = "7")), notes = "ok") as BuildResult.Ok
        assertEquals(1, result.request.measurements.size)
    }

    @Test
    fun requestSerializesWithApiFieldNames() {
        val json = AppJson.encodeToString((build(notes = "x") as BuildResult.Ok).request)
        assertTrue(json, json.contains("\"clientRequestId\":\"id-1\""))
        assertTrue(json, json.contains("\"isDone\":true"))
        assertTrue(json, json.contains("\"measurements\":[]"))
    }
}

class SyncPolicyTest {
    @Test
    fun successAndNetworkOutcomesAreClassified() {
        assertEquals(SyncAction.Done, SyncPolicy.classify(200))
        assertEquals(SyncAction.Done, SyncPolicy.classify(201))
        assertEquals(SyncAction.RetryLater, SyncPolicy.classify(null))
        assertEquals(SyncAction.RetryLater, SyncPolicy.classify(0))
        assertEquals(SyncAction.RetryLater, SyncPolicy.classify(503))
        assertEquals(SyncAction.RetryLater, SyncPolicy.classify(429))
    }

    @Test
    fun clientErrorsAreKeptWithReason() {
        for (code in listOf(400, 403, 404, 409, 422)) assertEquals(SyncAction.KeepWithError, SyncPolicy.classify(code))
    }
}

class ModelsTest {
    @Test
    fun apiResponsesAreParsedIgnoringUnknownFields() {
        val objects = AppJson.decodeFromString<List<WaterObjectDto>>(
            """[{"id":"1","name":"Басейн","type":"Pool","address":"Харків","timeZone":"Europe/Kyiv","unitSystem":"Imperial","qrCode":"AQC-1","extra":5}]""",
        )
        assertEquals("AQC-1", objects.single().qrCode)
        assertEquals("Imperial", objects.single().unitSystem)
        val tasks = AppJson.decodeFromString<List<ServiceTaskDto>>(
            """[{"id":"t","waterObjectId":"1","title":"Обхід","status":"Planned","dueDate":"2026-12-16","assigneeId":null}]""",
        )
        assertEquals("2026-12-16", tasks.single().dueDate)
        assertNull(tasks.single().assigneeId)
    }

    @Test
    fun reportRequestRoundTrips() {
        val request = ServiceReportRequest("id", "n", "2026-12-15T10:00:00Z", emptyList(), emptyList())
        assertEquals(request, AppJson.decodeFromString<ServiceReportRequest>(AppJson.encodeToString(request)))
    }
}

class ConsoleMaskTest {
    @Test
    fun secretsAreHiddenInTheTerminal() {
        assertEquals("unlock ******", maskSecrets("unlock 123456"))
        assertEquals("key ******", maskSecrets("key ABCDEF"))
        assertEquals("wifi Pool ******", maskSecrets("wifi Pool secret"))
        assertEquals("wifi Pool", maskSecrets("wifi Pool"))
        assertEquals("status", maskSecrets("status"))
    }
}
