package io.github.rel4xi0n.mbb.server

import io.github.rel4xi0n.mbb.server.hid.HidSink
import io.github.rel4xi0n.mbb.server.protocol.EdgeHit
import io.github.rel4xi0n.mbb.server.protocol.FrameReader
import io.github.rel4xi0n.mbb.server.protocol.FrameWriter
import io.github.rel4xi0n.mbb.server.protocol.KeyboardReport
import io.github.rel4xi0n.mbb.server.protocol.MouseButtons
import io.github.rel4xi0n.mbb.server.protocol.MouseMove
import io.github.rel4xi0n.mbb.server.protocol.Ping
import io.github.rel4xi0n.mbb.server.protocol.Pong
import io.github.rel4xi0n.mbb.server.protocol.ReleaseAll
import io.github.rel4xi0n.mbb.server.protocol.Wake
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.ByteArrayInputStream
import java.io.ByteArrayOutputStream

class DispatcherTest {
    private class FakeSink : HidSink {
        val reports = mutableListOf<ByteArray>()
        override fun send(report: ByteArray) {
            reports += report
        }
        override fun close() = Unit
    }

    private fun bytes(vararg v: Int) = ByteArray(v.size) { v[it].toByte() }

    private val mouse = FakeSink()
    private val keyboard = FakeSink()
    private var wakes = 0
    private var cursorAt: CursorPos? = CursorPos(540f, 1000f)
    private val dispatcher = Dispatcher(mouse, keyboard, cursor = { cursorAt }) { wakes++ }

    @Test
    fun mouseMoveWritesReport() {
        dispatcher.handle(MouseMove(5, -3))
        assertArrayEquals(bytes(0, 5, -3, 0, 0), mouse.reports.single())
    }

    @Test
    fun keyboardForwardsReport() {
        dispatcher.handle(KeyboardReport(0x02, intArrayOf(0x04, 0, 0, 0, 0, 0)))
        assertArrayEquals(bytes(0x02, 0, 0x04, 0, 0, 0, 0, 0), keyboard.reports.single())
    }

    @Test
    fun releaseAllSendsEmptyReports() {
        dispatcher.handle(MouseButtons(0b11))
        dispatcher.handle(KeyboardReport(0x02, intArrayOf(0x04, 0, 0, 0, 0, 0)))

        dispatcher.handle(ReleaseAll)

        assertArrayEquals(ByteArray(5), mouse.reports.last())
        assertArrayEquals(ByteArray(8), keyboard.reports.last())
    }

    @Test
    fun releasesAllOnStreamEnd() {
        val input = ByteArrayInputStream(
            FrameWriter.encode(MouseButtons(0b1)) +
                FrameWriter.encode(KeyboardReport(0, intArrayOf(0x04, 0, 0, 0, 0, 0))),
        )

        Server.serveOnce(input, ByteArrayOutputStream(), dispatcher)

        assertArrayEquals(ByteArray(5), mouse.reports.last())
        assertArrayEquals(ByteArray(8), keyboard.reports.last())
    }

    @Test
    fun pingIsAnsweredWithPong() {
        val out = ByteArrayOutputStream()

        Server.serveOnce(ByteArrayInputStream(FrameWriter.encode(Ping(42))), out, dispatcher)

        val replies = FrameReader(ByteArrayInputStream(out.toByteArray()))
        assertEquals(Pong(42), replies.readNext())
    }

    @Test
    fun wakeInvokesCallback() {
        dispatcher.handle(Wake)
        assertEquals(1, wakes)
        assertTrue(mouse.reports.isEmpty())
    }

    @Test
    fun moveUpAtTopEdgeReportsEdgeHit() {
        cursorAt = CursorPos(540.4f, 0f)
        assertEquals(EdgeHit(EdgeHit.TOP, 540, 0), dispatcher.handle(MouseMove(0, -5)))
    }

    @Test
    fun moveUpBelowTopReportsNothing() {
        cursorAt = CursorPos(540f, 300f)
        assertNull(dispatcher.handle(MouseMove(0, -5)))
    }

    @Test
    fun moveDownAtTopReportsNothing() {
        cursorAt = CursorPos(540f, 0f)
        assertNull(dispatcher.handle(MouseMove(3, 5)))
    }

    @Test
    fun unknownCursorPositionReportsNothing() {
        cursorAt = null
        assertNull(dispatcher.handle(MouseMove(0, -5)))
    }

    @Test
    fun edgeHitIsSentToPc() {
        cursorAt = CursorPos(100f, 0f)
        val out = ByteArrayOutputStream()

        Server.serveOnce(ByteArrayInputStream(FrameWriter.encode(MouseMove(0, -5))), out, dispatcher)

        assertEquals(EdgeHit(EdgeHit.TOP, 100, 0), FrameReader(ByteArrayInputStream(out.toByteArray())).readNext())
    }
}
