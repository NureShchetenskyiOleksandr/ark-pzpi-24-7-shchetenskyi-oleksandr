package ua.aquacontour.technician.domain

import java.io.ByteArrayOutputStream

/**
 * Рядковий протокол сервісного BLE-каналу пристрою (сервіс типу Nordic UART).
 * Запис: рядок команди, що закінчується символом нового рядка, у пакетах до [CHUNK] байтів.
 * Відповідь: текст, що закінчується байтом EOT (0x04), у пакетах сповіщень.
 */
object LineProtocol {
    const val EOT: Int = 0x04
    const val CHUNK = 20

    fun chunks(line: String): List<ByteArray> {
        val bytes = (line.trim() + "\n").toByteArray(Charsets.UTF_8)
        return bytes.toList().chunked(CHUNK).map { it.toByteArray() }
    }
}

/** Збирає пакети сповіщень у повні відповіді; пакет може розрізати багатобайтовий символ. */
class ReplyAssembler {
    private val buffer = ByteArrayOutputStream()

    /** Повертає відповіді, завершені в цьому пакеті. */
    fun feed(bytes: ByteArray): List<String> {
        val replies = mutableListOf<String>()
        for (byte in bytes) {
            if (byte.toInt() == LineProtocol.EOT) {
                replies += buffer.toString(Charsets.UTF_8.name()).trimEnd('\n', '\r')
                buffer.reset()
            } else {
                buffer.write(byte.toInt())
            }
        }
        return replies
    }

    fun reset() = buffer.reset()
}
