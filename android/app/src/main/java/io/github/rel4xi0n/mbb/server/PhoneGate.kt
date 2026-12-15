package io.github.rel4xi0n.mbb.server

import kotlin.math.abs
import kotlin.math.max
import kotlin.math.min

/**
 * The stretch of the phone's edge the cursor comes and goes through, in permille of that edge seen from the desk.
 * The PC maps it onto the monitor's stretch; the two are set independently, each on its own ruler.
 */
data class Gate(val from: Double, val to: Double) {
    /** With a little slack, so a cursor put on the very end can go straight back. */
    operator fun contains(along: Int) = along >= from - SLACK && along <= to + SLACK

    companion object {
        val WHOLE = Gate(0.0, 1000.0)
        private const val SLACK = 10.0
    }
}

/** Drags the gate on the phone's ruler: by its middle, or by an end. Positions are millimetres along the edge. */
class GateHandle {
    private enum class Part { START, END, MIDDLE }

    var gate = Gate.WHOLE

    private var held: Part? = null
    private var length = 1.0
    private var from = 0.0 // where the ends were when it was taken hold of
    private var to = 1.0
    private var moved = 0.0
    private var lastPress = Long.MIN_VALUE / 2
    private var lastAt = 0.0

    val isHeld get() = held != null

    /** Takes hold of it at [at] on an edge [lengthMm] long. True when that alone changed the gate. */
    fun press(at: Double, lengthMm: Double, nowMs: Long): Boolean {
        val again = nowMs - lastPress < DOUBLE_PRESS_MS && abs(at - lastAt) < REACH_MM
        lastPress = if (again) Long.MIN_VALUE / 2 else nowMs
        lastAt = at
        length = lengthMm
        moved = 0.0
        val before = gate
        if (again) {
            held = null
            gate = Gate.WHOLE
            return gate != before
        }
        from = gate.from * length / 1000
        to = gate.to * length / 1000
        val inside = min(REACH_MM, (to - from) / 3)
        held = when {
            at >= from - REACH_MM && at <= from + inside -> Part.START
            at >= to - inside && at <= to + REACH_MM -> Part.END
            else -> Part.MIDDLE
        }
        if (at < from - REACH_MM || at > to + REACH_MM) {
            // Beside it: bring its middle here and go on dragging from there.
            val half = (to - from) / 2
            val middle = at.coerceIn(half, max(half, length - half))
            from = middle - half
            to = middle + half
            apply()
        }
        return gate != before
    }

    /** The hand went [by] millimetres on. True when the gate changed. */
    fun move(by: Double): Boolean {
        if (held == null) return false
        val before = gate
        moved += by
        apply()
        return gate != before
    }

    fun release() {
        held = null
    }

    private fun apply() {
        val least = min(MIN_MM, length)
        var f = from
        var t = to
        when (held) {
            Part.START -> f = (from + moved).coerceIn(0.0, max(0.0, to - least))
            Part.END -> t = (to + moved).coerceIn(min(length, from + least), length)
            Part.MIDDLE -> if (to - from >= length - 0.5) {
                // The whole edge has no room to move: it slides out past the corner and gets shorter.
                val by = moved.coerceIn(least - length, length - least)
                f = max(0.0, by)
                t = min(length, length + by)
            } else {
                val by = moved.coerceIn(-from, length - to)
                f = from + by
                t = to + by
                val off = length / 2 - (f + t) / 2
                if (abs(off) <= CATCH_MM) {
                    f += off
                    t += off
                }
            }
            null -> return
        }
        gate = Gate((f / length * 1000).coerceIn(0.0, 1000.0), (t / length * 1000).coerceIn(0.0, 1000.0))
    }

    private companion object {
        const val MIN_MM = 5.0
        const val REACH_MM = 3.0
        const val CATCH_MM = 1.5
        const val DOUBLE_PRESS_MS = 400
    }
}
