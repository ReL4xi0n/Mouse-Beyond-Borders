package io.github.rel4xi0n.mbb.server

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class PhoneGateTest {
    private val length = 148.0
    private var now = 0L

    /** The gate in whole millimetres after pressing at [press] and dragging by [by]. */
    private fun GateHandle.drag(press: Double, by: Double): Pair<Long, Long> {
        now += 1000
        press(press, length, now)
        move(by)
        release()
        return mm()
    }

    private fun GateHandle.mm() = Math.round(gate.from * length / 1000) to Math.round(gate.to * length / 1000)

    private fun set(from: Double, to: Double) = GateHandle().apply { gate = Gate(from / length * 1000, to / length * 1000) }

    @Test
    fun anEndIsDraggedAlone() {
        assertEquals(0L to 10L, GateHandle().drag(press = 147.0, by = -138.0))
        assertEquals(30L to 148L, GateHandle().drag(press = 1.0, by = 30.0))
    }

    @Test
    fun theMiddleMovesBothEnds_AndStopsAtTheCorner() {
        assertEquals(50L to 70L, set(20.0, 40.0).drag(press = 30.0, by = 30.0))
        assertEquals(0L to 20L, set(20.0, 40.0).drag(press = 30.0, by = -90.0))
        assertEquals(128L to 148L, set(20.0, 40.0).drag(press = 30.0, by = 200.0))
    }

    @Test
    fun theWholeEdgeSlidesOutPastTheCorner() {
        val h = GateHandle()
        h.press(70.0, length, 0)
        h.move(40.0)
        assertEquals(40L to 148L, h.mm())
        h.move(-60.0) // still held: back, and out on the other side
        assertEquals(0L to 128L, h.mm())
    }

    @Test
    fun itCatchesOnThePhonesMiddle() {
        assertEquals(64L to 84L, set(20.0, 40.0).drag(press = 30.0, by = 43.2)) // 0.8 mm off
    }

    @Test
    fun itNeverGetsTooShortToHold() {
        assertEquals(0L to 5L, GateHandle().drag(press = 147.0, by = -147.0))
        assertEquals(143L to 148L, GateHandle().drag(press = 1.0, by = 147.0))
    }

    @Test
    fun aShortGateCanStillBeMovedByItsMiddle() {
        assertEquals(50L to 56L, set(20.0, 26.0).drag(press = 23.0, by = 30.0))
    }

    @Test
    fun pressingBesideItBringsItThere() {
        val h = set(20.0, 40.0)
        assertTrue(h.press(100.0, length, 0))
        assertEquals(90L to 110L, h.mm())
    }

    @Test
    fun aDoublePressTakesTheWholeEdgeAgain() {
        val h = set(20.0, 40.0)
        h.press(30.0, length, 1000)
        h.release()
        assertTrue(h.press(30.0, length, 1200))
        assertEquals(Gate.WHOLE, h.gate)
        assertFalse(h.move(10.0)) // and is not held
    }

    @Test
    fun nothingMovesUnlessHeld() {
        assertFalse(GateHandle().move(10.0))
    }
}
