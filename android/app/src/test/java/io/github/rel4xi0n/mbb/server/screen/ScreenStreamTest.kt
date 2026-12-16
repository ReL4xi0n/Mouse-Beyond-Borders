package io.github.rel4xi0n.mbb.server.screen

import io.github.rel4xi0n.mbb.server.Size
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.ByteArrayOutputStream

class ScreenStreamTest {
    @Test
    fun theLongerSideIsLimitedAndBothFitTheCodecsBlocks() {
        assertEquals(1600 to 736, videoSize(Size(2340, 1080), 1600))
        assertEquals(736 to 1600, videoSize(Size(1080, 2340), 1600))
    }

    @Test
    fun aSmallScreenIsNotEnlarged() {
        assertEquals(1280 to 720, videoSize(Size(1280, 720), 1600))
    }

    @Test
    fun noSideVanishes() {
        assertEquals(1600 to 16, videoSize(Size(100_000, 10), 1600))
    }

    @Test
    fun packetsCarryKindLengthAndPayload() {
        val out = ByteArrayOutputStream()
        val packets = PacketWriter(out)
        packets.size(1600, 736)
        packets.data(byteArrayOf(7, 8, 9), 3)
        assertArrayEquals(
            byteArrayOf(1, 0, 0, 0, 4, 6, 64, 2, -32, 2, 0, 0, 0, 3, 7, 8, 9),
            out.toByteArray(),
        )
    }

    @Test
    fun framesWaitUntilThePcHasTakenEarlierOnes() {
        val window = FrameWindow(2)
        assertTrue(window.waitForRoom(0))
        window.sent()
        window.sent()
        assertFalse(window.waitForRoom(1))
        window.taken()
        assertTrue(window.waitForRoom(0))
    }

    @Test
    fun aClosedWindowLetsNobodyWait() {
        val window = FrameWindow(1)
        window.sent()
        window.close()
        assertFalse(window.waitForRoom(60_000))
        assertTrue(window.closed)
    }
}
