package io.github.rel4xi0n.mbb.server

import kotlin.math.roundToInt

/**
 * Turns PC pixels into HID counts so the phone cursor moves [speed] phone pixels per PC pixel.
 * [pixelsPerCount] is what Android does with one count (see [MouseGain]); the remainder that does not
 * fill a whole count is carried to the next move, so slow, fine moves are not lost.
 */
class PointerScaler(private val pixelsPerCount: Double = 1.0) {
    var speed: Double = 1.0

    private var restX = 0.0
    private var restY = 0.0

    /** Counts that move the cursor [pixels] at speed 1, for placing it; the carried remainder is left alone. */
    fun countsFor(pixels: Double): Int = (pixels / pixelsPerCount).roundToInt()

    fun scale(dx: Int, dy: Int): Pair<Int, Int> {
        val x = dx * speed / pixelsPerCount + restX
        val y = dy * speed / pixelsPerCount + restY
        val cx = x.roundToInt()
        val cy = y.roundToInt()
        restX = x - cx
        restY = y - cy
        return cx to cy
    }
}
