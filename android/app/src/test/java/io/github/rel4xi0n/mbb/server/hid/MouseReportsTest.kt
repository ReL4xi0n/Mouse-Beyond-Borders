package io.github.rel4xi0n.mbb.server.hid

import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class MouseReportsTest {
    private fun bytes(vararg v: Int) = ByteArray(v.size) { v[it].toByte() }

    @Test
    fun smallMoveIsOneReport() {
        val reports = MouseReports().move(5, -3)
        assertEquals(1, reports.size)
        assertArrayEquals(bytes(0, 5, -3, 0, 0), reports[0])
    }

    @Test
    fun zeroMoveSendsNothing() {
        assertTrue(MouseReports().move(0, 0).isEmpty())
    }

    @Test
    fun splitsLargeDeltasWithoutLoss() {
        val reports = MouseReports().move(300, -260)
        assertEquals(300, reports.sumOf { it[1].toInt() })
        assertEquals(-260, reports.sumOf { it[2].toInt() })
        assertTrue(reports.all { r -> r[1] in -127..127 && r[2] in -127..127 })
    }

    @Test
    fun reportsCarryButtonState() {
        val m = MouseReports()
        assertArrayEquals(bytes(1, 0, 0, 0, 0), m.buttons(0b1))
        assertEquals(1, m.buttonState)
        assertEquals(1, m.move(1, 0)[0][0].toInt())
        assertEquals(1, m.wheel(1, 0)[0][0].toInt())
    }

    @Test
    fun wheelClamps() {
        val reports = MouseReports().wheel(200, -3)
        assertEquals(200, reports.sumOf { it[3].toInt() })
        assertEquals(-3, reports.sumOf { it[4].toInt() })
        assertTrue(reports.all { it[3] <= 127 })
    }

    @Test
    fun keyboardReportLayout() {
        assertArrayEquals(
            bytes(0x02, 0, 0x04, 0, 0, 0, 0, 0),
            keyboardReport(0x02, intArrayOf(0x04, 0, 0, 0, 0, 0)),
        )
    }

    @Test
    fun mouseDescriptorDeclares5ByteReport() {
        assertEquals(40, inputBits(HidDescriptors.MOUSE))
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
