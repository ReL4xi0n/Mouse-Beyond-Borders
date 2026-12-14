package io.github.rel4xi0n.mbb.server

import java.io.File

/** Runs a command on the phone and returns its standard output. */
fun interface Shell {
    fun run(vararg args: String): String

    companion object {
        val SYSTEM = Shell { args ->
            val process = ProcessBuilder(*args).redirectErrorStream(true).start()
            process.inputStream.bufferedReader().readText().also { process.waitFor() }
        }
    }
}

/**
 * Reads a mouse's acceleration curve from `dumpsys input`.
 *
 * Android 15+ scales each count by a density factor (XScale) and a gain from its acceleration curve.
 * Only a flat curve (acceleration off: one `{inf, gain, 0}` segment) is linear, so only then can the
 * PC undo it exactly. [flatGain] returns XScale x gain for a flat curve and null otherwise; the server
 * uses it to know when its settings are live. The number is NOT pixels per count (on a Galaxy A54 the
 * cursor moves ~7x less, the curve's input is not raw counts); [GainCalibrator] measures that.
 */
object MouseCurve {
    // Both braces escaped: Android's ICU regex engine rejects a bare '}' that the JVM accepts.
    private val curveLine = Regex("""\{\s*([^,]+),\s*([-\d.]+),\s*([-\d.]+)\s*\}""")
    private val xScale = Regex("""XScale:\s*([\d.]+)""")

    fun flatGain(dumpsys: String, deviceName: String): Double? {
        val start = Regex("""\n\s*Device \d+: ${Regex.escape(deviceName)}\n""").find(dumpsys) ?: return null
        val rest = dumpsys.substring(start.range.last)
        val block = Regex("""\n\s*Device \d+: """).find(rest)?.let { rest.substring(0, it.range.first) } ?: rest

        val scale = xScale.find(block)?.groupValues?.get(1)?.toDoubleOrNull() ?: return null
        val curve = block.substringAfter("Acceleration Curve", "").lineSequence()
            .drop(1)
            .takeWhile { curveLine.containsMatchIn(it) }
            .mapNotNull { curveLine.find(it) }
            .toList()
        val flat = curve.singleOrNull()?.takeIf { it.groupValues[1].trim() == "inf" } ?: return null
        val gain = flat.groupValues[2].toDoubleOrNull() ?: return null
        return scale * gain
    }
}

/**
 * Puts the phone's mouse into a linear, low-gain mode while the PC drives it, and puts the user's own
 * settings back afterwards. The originals go to [stash] first, so a server that was killed before it
 * could restore them still restores the true originals on its next start.
 */
class PointerSettings(private val shell: Shell, private val stash: File) {
    fun apply() {
        if (!stash.exists()) {
            val originals = KEYS.joinToString("\n") { "$it=${get(it)}" }
            stash.writeText(originals)
        }
        put(SPEED, MIN_SPEED)
        put(ACCELERATION, "0")
    }

    fun restore() {
        if (!stash.exists()) return
        stash.readLines().filter { '=' in it }.forEach { line ->
            val (key, value) = line.split('=', limit = 2)
            if (value == "null") shell.run("settings", "delete", "system", key) else put(key, value)
        }
        stash.delete()
    }

    private fun get(key: String) = shell.run("settings", "get", "system", key).trim()

    private fun put(key: String, value: String) {
        shell.run("settings", "put", "system", key, value)
    }

    companion object {
        const val SPEED = "pointer_speed"
        const val ACCELERATION = "mouse_pointer_acceleration_enabled"
        private val KEYS = listOf(SPEED, ACCELERATION)

        /** Lowest Android pointer speed: a gain under one pixel per count, so every PC pixel can be matched. */
        const val MIN_SPEED = "-7"
    }
}
