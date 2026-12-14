package io.github.rel4xi0n.mbb.server

import org.junit.Assert.assertEquals
import org.junit.Test

class PointerScalerTest {
    @Test
    fun identityByDefault() {
        assertEquals(5 to -3, PointerScaler().scale(5, -3))
    }

    @Test
    fun convertsPixelsToCountsWithTheDeviceGain() {
        // 0.25 px per count: one PC pixel needs four counts for a 1:1 match.
        assertEquals(40 to -8, PointerScaler(pixelsPerCount = 0.25).scale(10, -2))
    }

    @Test
    fun speedMultipliesTheResult() {
        val scaler = PointerScaler(pixelsPerCount = 0.5).apply { speed = 1.5 }
        assertEquals(30 to 0, scaler.scale(10, 0))
    }

    @Test
    fun carriesFractionsSoSlowMovesAreNotLost() {
        // 0.4 counts per pixel: single-pixel moves must still add up to 4 counts over 10 pixels.
        val scaler = PointerScaler(pixelsPerCount = 2.5)
        var total = 0
        repeat(10) { total += scaler.scale(1, 0).first }
        assertEquals(4, total)
    }

    @Test
    fun countsForIgnoresSpeedAndTheCarriedRemainder() {
        val scaler = PointerScaler(pixelsPerCount = 2.0).apply { speed = 3.0 }
        scaler.scale(1, 0) // leaves a remainder behind
        assertEquals(50, scaler.countsFor(100.0))
        assertEquals(-50, scaler.countsFor(-100.0))
    }

    @Test
    fun fractionsCarryPerAxis() {
        // Half a count per pixel on each axis: two moves of (1, -1) must add up to (1, -1).
        val scaler = PointerScaler(pixelsPerCount = 2.0)
        val a = scaler.scale(1, -1)
        val b = scaler.scale(1, -1)
        assertEquals(1 to -1, (a.first + b.first) to (a.second + b.second))
    }
}
