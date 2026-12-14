package io.github.rel4xi0n.mbb.server

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder

class PointerTuningTest {
    @get:Rule
    val tmp = TemporaryFolder()

    // Trimmed from a real `dumpsys input` on a Galaxy A54 (Android 16).
    private fun dump(curve: String) = """
Event Hub State:
  Devices:
    11: MBB Mouse
      Classes: CURSOR | EXTERNAL
Input Reader State (Nums of device: 8):
  Device 8: MBB Keyboard
    Keyboard Input Mapper:
      XScale: 9.000
  Device 7: MBB Mouse
    Sources: MOUSE
    Cursor Input Mapper:
      XScale: 1.406
      YScale: 1.406
      Acceleration Curve {maxPointerSpeedMmPerS, baseGain, reciprocal}:
$curve
      VWheelScale: 1.000
  Device 6: hall
      XScale: 7.000
      Acceleration Curve {maxPointerSpeedMmPerS, baseGain, reciprocal}:
        {inf, 5.000000, 0.000000}
"""

    @Test
    fun flatCurveGivesScaleTimesGain() {
        val gain = MouseCurve.flatGain(dump("        {inf, 0.204160, 0.000000}"), "MBB Mouse")
        assertEquals(1.406 * 0.20416, gain!!, 1e-9)
    }

    @Test
    fun acceleratedCurveIsNotUsable() {
        val curve = """
        {32.002000, 2.041600, 0.000000}
        {inf, 9.625600, -708.835840}""".trimStart('\n')
        assertNull(MouseCurve.flatGain(dump(curve), "MBB Mouse"))
    }

    @Test
    fun missingDeviceGivesNull() {
        assertNull(MouseCurve.flatGain(dump("        {inf, 0.204160, 0.000000}"), "Other Mouse"))
    }

    private class FakeShell(val values: MutableMap<String, String>) : Shell {
        val calls = mutableListOf<List<String>>()
        override fun run(vararg args: String): String {
            calls += args.toList()
            // settings get|put|delete system <key> [value]
            val key = args[3]
            return when (args[1]) {
                "get" -> values[key] ?: "null"
                "put" -> { values[key] = args[4]; "" }
                "delete" -> { values.remove(key); "Deleted 1 rows" }
                else -> error("unexpected ${args.toList()}")
            }
        }
    }

    @Test
    fun applySetsLinearLowGainAndRestorePutsOriginalsBack() {
        val values = mutableMapOf("pointer_speed" to "3")
        val shell = FakeShell(values)
        val settings = PointerSettings(shell, tmp.root.resolve("stash"))

        settings.apply()
        assertEquals("-7", values["pointer_speed"])
        assertEquals("0", values["mouse_pointer_acceleration_enabled"])

        settings.restore()
        assertEquals(mapOf("pointer_speed" to "3"), values) // the unset key is deleted again, not set to "null"
        assertFalse(tmp.root.resolve("stash").exists())
    }

    @Test
    fun applyAfterACrashKeepsTheTrueOriginals() {
        val values = mutableMapOf("pointer_speed" to "2", "mouse_pointer_acceleration_enabled" to "1")
        val stash = tmp.root.resolve("stash")
        PointerSettings(FakeShell(values), stash).apply() // server killed here, never restored

        val second = PointerSettings(FakeShell(values), stash)
        second.apply()
        second.restore()

        assertEquals(mapOf("pointer_speed" to "2", "mouse_pointer_acceleration_enabled" to "1"), values)
    }

    @Test
    fun restoreWithoutStashDoesNothing() {
        val shell = FakeShell(mutableMapOf("pointer_speed" to "-7"))
        PointerSettings(shell, tmp.root.resolve("stash")).restore()
        assertTrue(shell.calls.isEmpty())
    }
}
