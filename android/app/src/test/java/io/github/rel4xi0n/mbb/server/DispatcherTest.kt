package io.github.rel4xi0n.mbb.server

import io.github.rel4xi0n.mbb.server.hid.HidSink
import io.github.rel4xi0n.mbb.server.protocol.EdgeHit
import io.github.rel4xi0n.mbb.server.protocol.EnterAt
import io.github.rel4xi0n.mbb.server.protocol.HideRuler
import io.github.rel4xi0n.mbb.server.protocol.ShowRuler
import io.github.rel4xi0n.mbb.server.protocol.SetGate
import io.github.rel4xi0n.mbb.server.protocol.SetPhoneEdge
import io.github.rel4xi0n.mbb.server.protocol.SetPhoneTurn
import io.github.rel4xi0n.mbb.server.protocol.FrameReader
import io.github.rel4xi0n.mbb.server.protocol.FrameWriter
import io.github.rel4xi0n.mbb.server.protocol.KeyboardReport
import io.github.rel4xi0n.mbb.server.protocol.MouseButtons
import io.github.rel4xi0n.mbb.server.protocol.MouseMove
import io.github.rel4xi0n.mbb.server.protocol.Ping
import io.github.rel4xi0n.mbb.server.protocol.PointTo
import io.github.rel4xi0n.mbb.server.protocol.PointerSpeed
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
    private var displayIs: Size? = Size(1080, 2340)

    /** A dispatcher watching [edge], on a display whose size the test controls through [displayIs]. */
    private fun watching(edge: Int, scaler: PointerScaler = PointerScaler()) =
        Dispatcher(mouse, keyboard, cursor = { cursorAt }, scaler = scaler, display = { displayIs }) { }
            .also { it.handle(SetPhoneEdge(edge)) }

    private fun x16(r: ByteArray) = ((r[1].toInt() and 0xFF) or (r[2].toInt() shl 8)).toShort().toInt()
    private fun y16(r: ByteArray) = ((r[3].toInt() and 0xFF) or (r[4].toInt() shl 8)).toShort().toInt()

    @Test
    fun moveRightAtRightEdgeReportsEdgeHitWithAlong() {
        cursorAt = CursorPos(1079f, 1170f)
        assertEquals(EdgeHit(EdgeHit.RIGHT, 500), watching(EdgeHit.RIGHT).handle(MouseMove(4, 0)))
    }

    @Test
    fun moveDownAtBottomEdgeReportsEdgeHit() {
        cursorAt = CursorPos(540f, 2339f)
        assertEquals(EdgeHit(EdgeHit.BOTTOM, 500), watching(EdgeHit.BOTTOM).handle(MouseMove(0, 3)))
    }

    @Test
    fun moveLeftAtLeftEdgeReportsEdgeHit() {
        cursorAt = CursorPos(0f, 2339f)
        assertEquals(EdgeHit(EdgeHit.LEFT, 1000), watching(EdgeHit.LEFT).handle(MouseMove(-2, 0)))
    }

    @Test
    fun edgeHitUsesLiveDisplaySize() {
        displayIs = Size(2340, 1080) // the phone was turned to landscape after connecting
        cursorAt = CursorPos(2339f, 540f)
        assertEquals(EdgeHit(EdgeHit.RIGHT, 500), watching(EdgeHit.RIGHT).handle(MouseMove(5, 0)))
    }

    @Test
    fun movingAlongTheWatchedEdgeIsNotAHit() {
        cursorAt = CursorPos(540f, 0f)
        assertNull(watching(EdgeHit.TOP).handle(MouseMove(5, 0)))
        assertEquals(1, mouse.reports.size)
    }

    @Test
    fun otherEdgesDoNotReturn() {
        cursorAt = CursorPos(540f, 0f)
        assertNull(watching(EdgeHit.BOTTOM).handle(MouseMove(0, -5)))
    }

    @Test
    fun enterAtPutsTheCursorOnThatEdge() {
        cursorAt = CursorPos(100f, 900f)
        watching(EdgeHit.TOP, PointerScaler(pixelsPerCount = 0.5)).handle(EnterAt(EdgeHit.TOP, 1000))

        assertEquals(Math.round((1079 - 100) / 0.5).toInt(), mouse.reports.sumOf { x16(it) })
        assertTrue(mouse.reports.sumOf { y16(it) } <= -(900 / 0.5).toInt()) // overshoot: the screen clamps to y = 0
    }

    @Test
    fun enterAtRightEdgeLandsAtThatHeight() {
        cursorAt = CursorPos(500f, 500f)
        watching(EdgeHit.LEFT).handle(EnterAt(EdgeHit.RIGHT, 500))

        assertTrue(mouse.reports.sumOf { x16(it) } >= 1079 - 500)
        assertEquals(Math.round(0.5 * 2339 - 500).toInt(), mouse.reports.sumOf { y16(it) })
    }

    @Test
    fun mouseMoveWritesReport() {
        dispatcher.handle(MouseMove(5, -3))
        assertArrayEquals(bytes(0, 5, 0, -3, -1, 0, 0), mouse.reports.single())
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

        assertArrayEquals(ByteArray(7), mouse.reports.last())
        assertArrayEquals(ByteArray(8), keyboard.reports.last())
    }

    @Test
    fun releasesAllOnStreamEnd() {
        val input = ByteArrayInputStream(
            FrameWriter.encode(MouseButtons(0b1)) +
                FrameWriter.encode(KeyboardReport(0, intArrayOf(0x04, 0, 0, 0, 0, 0))),
        )

        Server.serveOnce(input, ByteArrayOutputStream(), dispatcher)

        assertArrayEquals(ByteArray(7), mouse.reports.last())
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
    fun moveIsScaledByTheDeviceGainAndSpeed() {
        val scaled = Dispatcher(mouse, keyboard, scaler = PointerScaler(pixelsPerCount = 0.5)) { }

        scaled.handle(MouseMove(3, 0))
        assertArrayEquals(bytes(0, 6, 0, 0, 0, 0, 0), mouse.reports.last())

        scaled.handle(PointerSpeed(2000))
        scaled.handle(MouseMove(3, 0))
        assertArrayEquals(bytes(0, 12, 0, 0, 0, 0, 0), mouse.reports.last())
    }

    @Test
    fun moveTooSmallForOneCountSendsNothing() {
        val scaled = Dispatcher(mouse, keyboard, scaler = PointerScaler(pixelsPerCount = 4.0)) { }
        scaled.handle(MouseMove(1, 0))
        assertTrue(mouse.reports.isEmpty())
    }

    @Test
    fun pointerSpeedIsClampedToASaneRange() {
        val scaler = PointerScaler()
        val scaled = Dispatcher(mouse, keyboard, scaler = scaler) { }
        scaled.handle(PointerSpeed(0))
        assertEquals(0.1, scaler.speed, 1e-9)
        scaled.handle(PointerSpeed(60000))
        assertEquals(10.0, scaler.speed, 1e-9)
    }

    @Test
    fun queuedMovesAreMergedIntoOneReport() {
        // A Wi-Fi stall delivers many frames at once; one report each would overflow the kernel buffer.
        val frames = (1..100).map { FrameWriter.encode(MouseMove(3, -1)) }.reduce(ByteArray::plus)

        Server.serveOnce(ByteArrayInputStream(frames), ByteArrayOutputStream(), dispatcher)

        val moves = mouse.reports.dropLast(1) // the last one is releaseAll's
        assertArrayEquals(bytes(0, 44, 1, -100, -1, 0, 0), moves.single()) // x 300 = 0x012C, y -100
    }

    @Test
    fun mergingKeepsOtherMessagesInOrder() {
        val frames = FrameWriter.encode(MouseMove(1, 0)) + FrameWriter.encode(MouseMove(1, 0)) +
            FrameWriter.encode(MouseButtons(1)) + FrameWriter.encode(MouseMove(5, 0))

        Server.serveOnce(ByteArrayInputStream(frames), ByteArrayOutputStream(), dispatcher)

        assertArrayEquals(bytes(0, 2, 0, 0, 0, 0, 0), mouse.reports[0])
        assertArrayEquals(bytes(1, 0, 0, 0, 0, 0, 0), mouse.reports[1])
        assertArrayEquals(bytes(1, 5, 0, 0, 0, 0, 0), mouse.reports[2])
    }

    @Test
    fun mergingStopsBeforeOverflowingAShort() {
        val frames = (1..3).map { FrameWriter.encode(MouseMove(20000, 0)) }.reduce(ByteArray::plus)

        Server.serveOnce(ByteArrayInputStream(frames), ByteArrayOutputStream(), dispatcher)

        val xs = mouse.reports.dropLast(1).map { ((it[1].toInt() and 0xFF) or (it[2].toInt() shl 8)).toShort().toInt() }
        assertEquals(60000, xs.sum())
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
        assertEquals(EdgeHit(EdgeHit.TOP, 501), dispatcher.handle(MouseMove(0, -5))) // 540.4 / 1079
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

        assertEquals(EdgeHit(EdgeHit.TOP, 93), FrameReader(ByteArrayInputStream(out.toByteArray())).readNext())
    }

    // --- a phone lying turned on the desk (top pointing left), screen locked upright, under the monitor ---

    private fun lyingTurned(scaler: PointerScaler = PointerScaler()) =
        watching(EdgeHit.TOP, scaler).also { it.handle(SetPhoneTurn(1)) }

    @Test
    fun turnedPhone_mouseMovesFollowTheDesk() {
        lyingTurned().handle(MouseMove(5, 0)) // desk right
        assertArrayEquals(bytes(0, 0, 0, 5, 0, 0, 0), mouse.reports.single()) // screen down
    }

    @Test
    fun turnedPhone_returnsThroughTheScreenEdgeFacingTheMonitor() {
        cursorAt = CursorPos(1079f, 585f) // on the screen's right edge, a quarter of the way down
        assertEquals(EdgeHit(EdgeHit.TOP, 250), lyingTurned().handle(MouseMove(0, -4))) // desk up
    }

    @Test
    fun turnedPhone_theOldScreenTopNoLongerReturns() {
        cursorAt = CursorPos(540f, 0f)
        assertNull(lyingTurned().handle(MouseMove(0, -4)))
    }

    @Test
    fun turnedPhone_entersOnTheScreenEdgeFacingTheMonitor() {
        cursorAt = CursorPos(500f, 500f)
        lyingTurned().handle(EnterAt(EdgeHit.TOP, 250))
        assertTrue(mouse.reports.sumOf { x16(it) } >= 1079 - 500) // pushed onto the right edge
        assertEquals(Math.round(0.25 * 2339 - 500).toInt(), mouse.reports.sumOf { y16(it) })
    }

    @Test
    fun turnedPhone_autoRotateCancelsTheTurn() {
        displayIs = Size(2340, 1080, rotation = 1) // the screen followed the phone
        cursorAt = CursorPos(585f, 0f)
        assertEquals(EdgeHit(EdgeHit.TOP, 250), lyingTurned().handle(MouseMove(0, -4)))
    }

    @Test
    fun turnedPhone_asksTheScreenToTurnWithIt() {
        val turns = mutableListOf<Int>()
        val d = Dispatcher(mouse, keyboard, turnScreen = { turns += it }) { }
        d.handle(SetPhoneTurn(3))
        d.handle(SetPhoneTurn(0))
        assertEquals(listOf(3, 0), turns)
    }

    @Test
    fun theRulerIsShownTheWayThePhoneLies_AndFollowsATurn() {
        val shown = mutableListOf<RulerView?>()
        val d = Dispatcher(mouse, keyboard, ruler = { shown += it }) { }
        val ruler = ShowRuler(EdgeHit.TOP, 1480)
        d.handle(SetPhoneTurn(3))
        d.handle(ruler)
        d.handle(SetPhoneTurn(1))
        d.handle(HideRuler)
        d.handle(SetPhoneTurn(0))
        fun view(turn: Int) = RulerView(ruler, Gate.WHOLE, turn, pointer = false)
        assertEquals(listOf(view(3), view(1), null), shown)
    }

    // --- the phone's own ruler: a screen 1080 px = 108 mm wide, so 10 px are 1 mm ---

    private val shown = mutableListOf<RulerView?>()

    private fun withRuler(edge: Int = EdgeHit.TOP, turn: Int = 0, lengthMm: Int = 108) =
        Dispatcher(mouse, keyboard, cursor = { cursorAt }, display = { displayIs }, ruler = { shown += it }, nowMs = { 0 }) { }.also {
            it.handle(SetPhoneTurn(turn))
            it.handle(SetPhoneEdge(edge))
            it.handle(ShowRuler(edge, lengthMm * 10))
        }

    @Test
    fun theMouseDragsTheGate_AndThePcHearsOfIt_ButNoAppDoes() {
        val d = withRuler()
        cursorAt = CursorPos(1075f, 40f) // on the right end
        assertNull(d.handle(MouseButtons(1)))
        assertEquals(SetGate(0, 500), d.handle(MouseMove(-540, 0)))
        assertEquals(500.0, shown.last()!!.gate.to, 0.01)
        d.handle(MouseButtons(0))
        assertNull(d.handle(MouseMove(-100, 0)))
        assertTrue("the button never reaches the screen", mouse.reports.all { it[0].toInt() == 0 })
    }

    @Test
    fun draggingTheGate_DoesNotReturnToThePc() {
        val d = withRuler()
        cursorAt = CursorPos(1075f, 0f)
        d.handle(MouseButtons(1))
        assertEquals(SetGate(0, 907), d.handle(MouseMove(-100, -5)))
    }

    @Test
    fun clicksBelowTheRulerGoToTheApps() {
        val d = withRuler()
        cursorAt = CursorPos(1075f, 400f)
        d.handle(MouseButtons(1))
        assertEquals(1, mouse.reports.last()[0].toInt())
        assertNull(d.handle(MouseMove(-100, 0)))
    }

    @Test
    fun clicksGoToTheApps_OnceTheRulerIsGone() {
        val d = withRuler()
        d.handle(HideRuler)
        cursorAt = CursorPos(1075f, 40f)
        d.handle(MouseButtons(1))
        assertEquals(1, mouse.reports.last()[0].toInt())
    }

    @Test
    fun turnedPhone_theGateIsDraggedAlongTheDesk() {
        val d = withRuler(turn = 1, lengthMm = 234) // top points left, screen upright: the monitor faces its right edge
        cursorAt = CursorPos(1070f, 2330f) // the desk's right end
        d.handle(MouseButtons(1))
        assertEquals(SetGate(0, 500), d.handle(MouseMove(-1170, 0)))
    }

    @Test
    fun itReturnsThroughTheGateOnly() {
        val d = watching(EdgeHit.TOP)
        d.handle(SetGate(0, 100))
        cursorAt = CursorPos(50f, 0f)
        assertEquals(EdgeHit(EdgeHit.TOP, 46), d.handle(MouseMove(0, -5)))
        cursorAt = CursorPos(540f, 0f)
        assertNull(d.handle(MouseMove(-7, -5)))
        assertEquals("beside it the cursor still slides along the edge", -7, x16(mouse.reports.last()))
    }

    @Test
    fun theRulerKnowsWhetherThePcsMouseIsOnThePhone() {
        val d = withRuler()
        d.handle(EnterAt(EdgeHit.TOP, 500))
        assertTrue(shown.last()!!.pointer)
        d.handle(ReleaseAll)
        assertTrue(!shown.last()!!.pointer)
    }

    @Test
    fun clipboardChunksGoToTheClipboard() {
        val got = mutableListOf<io.github.rel4xi0n.mbb.server.protocol.ClipboardChunk>()
        val d = Dispatcher(mouse, keyboard, clipboard = { got += it }) { }
        val chunk = io.github.rel4xi0n.mbb.server.protocol.ClipboardChunk(true, "x".toByteArray())
        assertEquals(null, d.handle(chunk))
        assertEquals(listOf(chunk), got)
    }

    // --- pointing at a place of the screen, from the phone's picture on the PC ---

    private var clock = 0L

    private fun pointing(pixelsPerCount: Double = 1.0, ruler: (RulerView?) -> Unit = {}) = Dispatcher(
        mouse, keyboard, cursor = { cursorAt }, scaler = PointerScaler(pixelsPerCount), display = { displayIs },
        ruler = ruler, nowMs = { clock },
    ) { }

    private fun moved() = mouse.reports.sumOf { x16(it) } to mouse.reports.sumOf { y16(it) }

    /** The wire's value for a pixel on a side of [pixels]. */
    private fun at(pixel: Int, pixels: Int) = Math.round(pixel * 65535.0 / (pixels - 1)).toInt()

    @Test
    fun pointToMovesTheCursorThere() {
        cursorAt = CursorPos(540f, 1000f)
        pointing().handle(PointTo(at(100, 1080), at(1200, 2340)))
        assertEquals(-440 to 200, moved())
    }

    @Test
    fun pointToUsesTheScreenAsShownAndItsGain() {
        displayIs = Size(2340, 1080, rotation = 1)
        cursorAt = CursorPos(0f, 0f)
        pointing(0.5).also { it.handle(SetPhoneTurn(3)) }.handle(PointTo(PointTo.END, PointTo.END))
        assertEquals(2 * 2339 to 2 * 1079, moved())
    }

    @Test
    fun quickPointsCountFromTheLastOneNotFromACursorStillOnItsWay() {
        val d = pointing()
        cursorAt = CursorPos(0f, 0f)
        d.handle(PointTo(at(100, 1080), 0))
        clock += 5 // Android has not moved the cursor yet
        d.handle(PointTo(at(150, 1080), 0))
        assertEquals(150 to 0, moved())
    }

    @Test
    fun afterAPauseTheRealCursorCounts() {
        val d = pointing()
        cursorAt = CursorPos(0f, 0f)
        d.handle(PointTo(at(100, 1080), 0))
        cursorAt = CursorPos(98f, 0f) // fell two short
        clock += 500
        d.handle(PointTo(at(110, 1080), 0))
        assertEquals(112 to 0, moved())
    }

    @Test
    fun aPressFirstPutsTheCursorExactlyThere() {
        val d = pointing()
        cursorAt = CursorPos(0f, 0f)
        d.handle(PointTo(at(100, 1080), 0))
        cursorAt = CursorPos(97f, 0f)
        clock += 500
        d.handle(MouseButtons(1))
        assertEquals(103 to 0, moved())
        assertEquals(1, mouse.reports.last()[0].toInt())
        assertEquals(0, mouse.reports.dropLast(1).last()[0].toInt()) // moved before the press, not dragged
    }

    @Test
    fun crossingOverForgetsThePoint() {
        val d = pointing()
        cursorAt = CursorPos(0f, 0f)
        d.handle(PointTo(at(100, 1080), 0))
        d.handle(MouseMove(5, 5))
        mouse.reports.clear()
        clock += 500
        d.handle(MouseButtons(1))
        assertEquals(0 to 0, moved())
    }

    @Test
    fun pointingNeverHandsControlBack() {
        cursorAt = CursorPos(540f, 0f)
        val d = pointing().also { it.handle(SetPhoneEdge(EdgeHit.TOP)) }
        assertNull(d.handle(PointTo(at(540, 1080), 0)))
    }

    @Test
    fun theRulerCanBeDraggedFromThePictureToo() {
        val d = pointing().also {
            it.handle(SetPhoneEdge(EdgeHit.TOP))
            it.handle(ShowRuler(EdgeHit.TOP, 1080, ShowRuler.NO_MARKER)) // 108 mm: 10 px to a millimetre
            it.handle(SetGate(0, 1000))
        }
        cursorAt = CursorPos(1079f, 5f) // the gate's far end
        d.handle(PointTo(PointTo.END, at(5, 2340)))
        clock += 500
        d.handle(MouseButtons(1))
        val reply = d.handle(PointTo(at(809, 1080), at(5, 2340))) // a quarter of the edge to the left
        assertEquals(SetGate(0, 750), reply)
    }
}
