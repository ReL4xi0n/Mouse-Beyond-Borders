package io.github.rel4xi0n.mbb.server.hid

import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class MouseReportsTest {
    private fun bytes(vararg v: Int) = ByteArray(v.size) { v[it].toByte() }

    /** 16-bit little-endian x and y of a mouse report. */
    private fun x(r: ByteArray) = ((r[1].toInt() and 0xFF) or (r[2].toInt() shl 8)).toShort().toInt()
    private fun y(r: ByteArray) = ((r[3].toInt() and 0xFF) or (r[4].toInt() shl 8)).toShort().toInt()

    @Test
    fun smallMoveIsOneReport() {
        val reports = MouseReports().move(5, -3)
        assertEquals(1, reports.size)
        assertArrayEquals(bytes(0, 5, 0, -3, -1, 0, 0), reports[0])
    }

    @Test
    fun zeroMoveSendsNothing() {
        assertTrue(MouseReports().move(0, 0).isEmpty())
    }

    @Test
    fun largeMoveIsStillOneReport() {
        // One report per move keeps a burst from overflowing the kernel's event buffer.
        val reports = MouseReports().move(3000, -2600)
        assertEquals(1, reports.size)
        assertEquals(3000, x(reports[0]))
        assertEquals(-2600, y(reports[0]))
    }

    @Test
    fun splitsDeltasBeyond16BitsWithoutLoss() {
        val reports = MouseReports().move(70000, -40000)
        assertEquals(70000, reports.sumOf { x(it) })
        assertEquals(-40000, reports.sumOf { y(it) })
        assertTrue(reports.all { x(it) in -32767..32767 && y(it) in -32767..32767 })
    }

    @Test
    fun reportsCarryButtonState() {
        val m = MouseReports()
        assertArrayEquals(bytes(1, 0, 0, 0, 0, 0, 0), m.buttons(0b1))
        assertEquals(1, m.buttonState)
        assertEquals(1, m.move(1, 0)[0][0].toInt())
        assertEquals(1, m.wheel(1, 0)[0][0].toInt())
    }

    @Test
    fun wheelClamps() {
        val reports = MouseReports().wheel(200, -3)
        assertEquals(200, reports.sumOf { it[5].toInt() })
        assertEquals(-3, reports.sumOf { it[6].toInt() })
        assertTrue(reports.all { it[5] <= 127 })
    }

    @Test
    fun keyboardReportLayout() {
        assertArrayEquals(
            bytes(0x02, 0, 0x04, 0, 0, 0, 0, 0),
            keyboardReport(0x02, intArrayOf(0x04, 0, 0, 0, 0, 0)),
        )
    }

    @Test
    fun mouseDescriptorDeclares7ByteReport() {
        assertEquals(56, inputBits(HidDescriptors.MOUSE))
    }

    @Test
    fun keyboardDescriptorDeclares8ByteReport() {
        assertEquals(64, inputBits(HidDescriptors.KEYBOARD))
    }

    /** Sums ReportSize * ReportCount over every Input main item of a HID report descriptor. */
    private fun inputBits(d: ByteArray): Int {
        var i = 0
        var size = 0
        var count = 0
        var bits = 0
        while (i < d.size) {
            val prefix = d[i].toInt() and 0xFF
            val len = when (prefix and 0x03) { 3 -> 4; else -> prefix and 0x03 }
            var value = 0
            for (k in 0 until len) value = value or ((d[i + 1 + k].toInt() and 0xFF) shl (8 * k))
            when (prefix and 0xFC) {
                0x74 -> size = value
                0x94 -> count = value
                0x80 -> bits += size * count
            }
            i += 1 + len
        }
        return bits
    }
}
