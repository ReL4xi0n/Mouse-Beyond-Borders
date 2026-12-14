package io.github.rel4xi0n.mbb.server

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class GainCalibratorTest {
    /** A cursor on a [width]-px-wide screen that moves [gain] px per count, clamped to the screen. */
    private class FakeCursor(var x: Float, val gain: Double, val width: Int = 1080) {
        val moves = mutableListOf<Int>()
        fun move(counts: Int) {
            moves += counts
            x = (x + counts * gain).toFloat().coerceIn(0f, width - 1f)
        }
        fun position() = CursorPos(x, 500f)
    }

    private fun calibrator(c: FakeCursor) =
        GainCalibrator(screenWidth = c.width, move = c::move, position = c::position, pause = {})

    @Test
    fun measuresTheGain() {
        val c = FakeCursor(x = 300f, gain = 0.042)
        assertEquals(0.042, calibrator(c).measure()!!, 0.001)
    }

    @Test
    fun measuresAHighGainWithoutHittingTheEdge() {
        val c = FakeCursor(x = 700f, gain = 5.0)
        assertEquals(5.0, calibrator(c).measure()!!, 0.05)
    }

    @Test
    fun movesTowardsTheRoomierSide() {
        val c = FakeCursor(x = 1000f, gain = 0.3)
        calibrator(c).measure()
        assert(c.moves.first() < 0) { "first move ${c.moves.first()} should go left" }
    }

    @Test
    fun putsTheCursorBackWhereItWas() {
        val c = FakeCursor(x = 300f, gain = 0.042)
        calibrator(c).measure()
        assertEquals(0, c.moves.sum())
        assertEquals(300f, c.x, 0.01f)
    }

    @Test
    fun unknownCursorGivesNull() {
        val calibrator = GainCalibrator(screenWidth = 1080, move = {}, position = { null }, pause = {})
        assertNull(calibrator.measure())
    }

    @Test
    fun cursorThatDoesNotMoveGivesNull() {
        val calibrator = GainCalibrator(screenWidth = 1080, move = {}, position = { CursorPos(300f, 0f) }, pause = {})
        assertNull(calibrator.measure())
    }
}
