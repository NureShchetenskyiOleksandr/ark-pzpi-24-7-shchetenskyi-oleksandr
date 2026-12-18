package ua.aquacontour.technician.domain

import java.time.DateTimeException
import java.time.Instant
import java.time.ZoneId
import java.time.format.DateTimeFormatter
import java.time.format.FormatStyle
import java.util.Locale

/** Час на сервері зберігається в UTC; технік бачить його за часовим поясом об'єкта. */
object TimeFormat {
    fun zone(id: String?): ZoneId = try {
        if (id.isNullOrBlank()) ZoneId.of("UTC") else ZoneId.of(id)
    } catch (e: DateTimeException) {
        ZoneId.of("UTC")
    }

    fun dateTime(instant: Instant, zoneId: String?, locale: Locale): String =
        DateTimeFormatter.ofLocalizedDateTime(FormatStyle.MEDIUM, FormatStyle.SHORT)
            .withLocale(locale).withZone(zone(zoneId)).format(instant)

    fun parseInstant(text: String): Instant? = try {
        Instant.parse(text)
    } catch (e: Exception) {
        try {
            java.time.OffsetDateTime.parse(text).toInstant()
        } catch (e2: Exception) {
            null
        }
    }
}
