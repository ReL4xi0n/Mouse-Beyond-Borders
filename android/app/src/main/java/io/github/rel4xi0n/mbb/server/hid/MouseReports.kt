package io.github.rel4xi0n.mbb.server.hid

/**
 * Builds input reports for [HidDescriptors.MOUSE]. Every report carries the current button state,
 * and deltas beyond one report's -127..127 range are split across several reports with no loss.
 */
class MouseReports {
    var buttonState: Int = 0
        private set

    fun buttons(mask: Int): ByteArray {
        buttonState = mask and 0x1F
        return report(0, 0, 0, 0)
    }

    fun move(dx: Int, dy: Int): List<ByteArray> = split(dx, dy) { x, y -> report(x, y, 0, 0) }

    fun wheel(vertical: Int, horizontal: Int): List<ByteArray> =
        split(vertical, horizontal) { v, h -> report(0, 0, v, h) }

    private fun report(x: Int, y: Int, wheel: Int, pan: Int) =
        byteArrayOf(buttonState.toByte(), x.toByte(), y.toByte(), wheel.toByte(), pan.toByte())

    private inline fun split(a: Int, b: Int, make: (Int, Int) -> ByteArray): List<ByteArray> {
        val out = ArrayList<ByteArray>()
        var ra = a
        var rb = b
        while (ra != 0 || rb != 0) {
            val sa = ra.coerceIn(-MAX, MAX)
            val sb = rb.coerceIn(-MAX, MAX)
            out += make(sa, sb)
            ra -= sa
            rb -= sb
        }
        return out
    }

    private companion object {
        const val MAX = 127
    }
}

/** 8-byte boot keyboard input report: [modifiers, reserved, k1..k6]. */
fun keyboardReport(modifiers: Int, usages: IntArray): ByteArray {
    val r = ByteArray(8)
    r[0] = modifiers.toByte()
    for (i in 0 until minOf(6, usages.size)) r[2 + i] = usages[i].toByte()
    return r
}
