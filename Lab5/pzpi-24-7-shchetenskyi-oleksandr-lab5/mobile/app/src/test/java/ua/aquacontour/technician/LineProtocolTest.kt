package ua.aquacontour.technician

import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test
import ua.aquacontour.technician.domain.LineProtocol
import ua.aquacontour.technician.domain.ReplyAssembler

class LineProtocolTest {
    @Test
    fun commandIsSplitIntoPacketsOfAtMost20BytesAndEndsWithNewline() {
        val line = "wifi БасейнMережа секретнийПароль"
        val packets = LineProtocol.chunks(line)
        assertTrue(packets.all { it.size <= LineProtocol.CHUNK })
        assertTrue(packets.size > 1)
        val joined = packets.fold(ByteArray(0)) { a, b -> a + b }
        assertEquals(line + "\n", joined.toString(Charsets.UTF_8))
    }

    @Test
    fun surroundingWhitespaceIsTrimmedBeforeSending() {
        val joined = LineProtocol.chunks("  status \n").fold(ByteArray(0)) { a, b -> a + b }
        assertEquals("status\n", joined.toString(Charsets.UTF_8))
    }

    @Test
    fun replyIsAssembledFromPacketsAndEndsAtEot() {
        val assembler = ReplyAssembler()
        val text = "версія: 1.0.0\nпомпа: Off"
        val bytes = text.toByteArray() + byteArrayOf(4)
        val replies = bytes.toList().chunked(20).flatMap { assembler.feed(it.toByteArray()) }
        assertEquals(listOf(text), replies)
    }

    @Test
    fun packetBoundaryMayCutMultiByteCharacter() {
        val assembler = ReplyAssembler()
        val bytes = "рівень".toByteArray() + byteArrayOf(4)
        val first = assembler.feed(bytes.copyOfRange(0, 3))   // розрізає літеру «і»
        val second = assembler.feed(bytes.copyOfRange(3, bytes.size))
        assertTrue(first.isEmpty())
        assertEquals(listOf("рівень"), second)
    }

    @Test
    fun twoRepliesInOnePacketAreSeparated() {
        val assembler = ReplyAssembler()
        val replies = assembler.feed("a".toByteArray() + byteArrayOf(4) + "b\n".toByteArray() + byteArrayOf(4))
        assertEquals(listOf("a", "b"), replies)
    }

    @Test
    fun incompleteReplyIsNotReturnedAndResetDropsIt() {
        val assembler = ReplyAssembler()
        assertTrue(assembler.feed("part".toByteArray()).isEmpty())
        assembler.reset()
        assertEquals(listOf("ok"), assembler.feed("ok".toByteArray() + byteArrayOf(4)))
    }
}
