package io.github.rel4xi0n.mbb.server

import kotlin.math.abs
import kotlin.math.roundToInt

/**
 * Measures how many phone pixels one HID count moves the cursor by moving it a little and reading
 * where it went, then putting it back. `dumpsys input` describes the curve but not its units, so the
 * real gain can only be trusted from the cursor itself.
 *
 * Moves go towards the roomier half of the screen: an edge would clamp the move, under-read the gain
 * and make the pointer too fast. A small probe sizes the real measurement, so even an unexpectedly high
 * gain cannot reach the edge.
 */
class GainCalibrator(
    private val screenWidth: Int,
    private val move: (counts: Int) -> Unit,
    private val position: () -> CursorPos?,
    private val pause: () -> Unit = { Thread.sleep(SETTLE_MS) },
) {
    fun measure(): Double? {
        val start = position() ?: return null
        val direction = if (start.x < screenWidth / 2f) 1 else -1
        val room = if (direction > 0) screenWidth - 1 - start.x else start.x

        val rough = step(direction * PROBE_COUNTS) ?: return null
        val counts = (TARGET_PX / rough).roundToInt()
            .coerceAtMost((room * 0.8 / rough).toInt())
            .coerceIn(PROBE_COUNTS, MAX_COUNTS)
        return step(direction * counts) ?: rough
    }

    /** Moves [counts] along x and back; returns pixels per count, or null if the cursor did not move. */
    private fun step(counts: Int): Double? {
        val before = settled() ?: return null
        move(counts)
        val after = settled()
        move(-counts)
        settled()
        if (after == null) return null
        val moved = abs(after.x - before.x)
        return if (moved < MIN_MOVE_PX) null else moved.toDouble() / abs(counts)
    }

    /** Polls until two reads agree, so a move still being processed is not read half-way. */
    private fun settled(): CursorPos? {
        var last = position() ?: return null
        repeat(MAX_POLLS) {
            pause()
            val now = position() ?: return null
            if (now == last) return now
            last = now
        }
        return last
    }

    private companion object {
        const val PROBE_COUNTS = 32
        const val TARGET_PX = 40.0
        const val MAX_COUNTS = 1500
        const val MIN_MOVE_PX = 0.25f
        const val MAX_POLLS = 40
        const val SETTLE_MS = 15L
    }
}
