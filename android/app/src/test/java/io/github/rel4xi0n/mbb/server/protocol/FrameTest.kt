package io.github.rel4xi0n.mbb.server.protocol

import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test
import java.io.ByteArrayInputStream

class FrameTest {
    private fun bytes(vararg v: Int) = ByteArray(v.size) { v[it].toByte() }
    private fun reader(vararg v: Int) = FrameReader(ByteArrayInputStream(bytes(*v)))

    @Test
    fun decodesMouseMove() {
        assertEquals(MouseMove(-2, 300), reader(0x00, 0x05, 0x01, 0xFF, 0xFE, 0x01, 0x2C).readNext())
    }

    @Test
    fun encodesAndDecodesPointerSpeed() {
        val frame = bytes(0x00, 0x03, 0x08, 0x05, 0xDC)
        assertArrayEquals(frame, FrameWriter.encode(PointerSpeed(1500)))
        assertEquals(PointerSpeed(1500), FrameReader(ByteArrayInputStream(frame)).readNext())
    }

    @Test
    fun decodesKeyboard() {
        val msg = reader(0x00, 0x08, 0x04, 0x02, 0x04, 0, 0, 0, 0, 0).readNext() as KeyboardReport
        assertEquals(0x02, msg.modifiers)
        assertArrayEquals(intArrayOf(0x04, 0, 0, 0, 0, 0), msg.usages)
    }

    @Test
    fun skipsUnknownType() {
        val r = reader(0x00, 0x03, 0x7E, 0xAA, 0xBB, 0x00, 0x01, 0x05)
        assertEquals(ReleaseAll, r.readNext())
        assertNull(r.readNext())
    }

    @Test
    fun returnsNullAtEnd() {
        assertNull(reader().readNext())
    }

    @Test
    fun decodesUnsignedSeqAndSignedWheel() {
        assertEquals(Ping(0xFFFF_FFFEL), reader(0x00, 0x05, 0x07, 0xFF, 0xFF, 0xFF, 0xFE).readNext())
        assertEquals(MouseWheel(-3, 2), reader(0x00, 0x03, 0x03, 0xFD, 0x02).readNext())
        assertEquals(MouseButtons(0b1_0101), reader(0x00, 0x02, 0x02, 0x15).readNext())
    }

    @Test
    fun encodesPongAndScreenInfo() {
        assertArrayEquals(bytes(0x00, 0x05, 0x81, 0x00, 0x00, 0x00, 0x07), FrameWriter.encode(Pong(7)))
        assertArrayEquals(
            bytes(0x00, 0x06, 0x82, 0x04, 0x38, 0x09, 0x24, 0x00),
            FrameWriter.encode(ScreenInfo(1080, 2340, 0)),
        )
    }

    @Test
    fun encodesAndDecodesEdgeHit() {
        roundTrip(EdgeHit(EdgeHit.TOP, 500), 0x00, 0x04, 0x83, 0x00, 0x01, 0xF4)
    }

    @Test
    fun encodesAndDecodesSetPhoneEdge() {
        roundTrip(SetPhoneEdge(EdgeHit.RIGHT), 0x00, 0x02, 0x0A, 0x03)
    }

    @Test
    fun encodesAndDecodesSetPhoneTurn() {
        roundTrip(SetPhoneTurn(3), 0x00, 0x02, 0x0C, 0x03)
    }

    @Test
    fun encodesAndDecodesTheRuler() {
        roundTrip(ShowRuler(EdgeHit.TOP, 1480, 300), 0x00, 0x06, 0x0D, 0x00, 0x05, 0xC8, 0x01, 0x2C)
        roundTrip(SetGate(68, 1000), 0x00, 0x05, 0x0F, 0x00, 0x44, 0x03, 0xE8)
        roundTrip(HideRuler, 0x00, 0x01, 0x0E)
    }

    @Test
    fun encodesAndDecodesPointTo() {
        roundTrip(PointTo(258, PointTo.END), 0x00, 0x05, 0x10, 0x01, 0x02, 0xFF, 0xFF)
    }

    @Test
    fun encodesAndDecodesEnterAt() {
        roundTrip(EnterAt(EdgeHit.LEFT, 1000), 0x00, 0x04, 0x0B, 0x02, 0x03, 0xE8)
    }

    @Test
    fun encodesAndDecodesClipboardChunk() {
        roundTrip(ClipboardChunk(true, "ığ".toByteArray()), 0x00, 0x06, 0x09, 0x01, 0xC4, 0xB1, 0xC4, 0x9F)
        roundTrip(ClipboardChunk(false, ByteArray(0)), 0x00, 0x02, 0x09, 0x00)
    }

    private fun roundTrip(message: Message, vararg frame: Int) {
        assertArrayEquals(bytes(*frame), FrameWriter.encode(message))
        assertEquals(message, FrameReader(ByteArrayInputStream(bytes(*frame))).readNext())
    }
}
