package io.github.rel4xi0n.mbb.server

import org.junit.Assert.assertEquals
import org.junit.Test

class RulerTicksTest {
    @Test
    fun ticksContinueTheMonitorsScale() {
        // The phone's edge faces the monitor from 12 mm left of its middle to 8 mm right of it; 10 px per mm.
        val ticks = rulerTicks(startMm = -12f, endMm = 8f, lengthPx = 200f)
        assertEquals(listOf(20f, 70f, 120f, 170f), ticks.map { Math.round(it.at).toFloat() })
        assertEquals(listOf(1, null, 0, null), ticks.map { it.cm })
    }

    @Test
    fun nothingToDrawForAnEmptyStretch() {
        assertEquals(emptyList<RulerTick>(), rulerTicks(5f, 5f, 200f))
    }
}
