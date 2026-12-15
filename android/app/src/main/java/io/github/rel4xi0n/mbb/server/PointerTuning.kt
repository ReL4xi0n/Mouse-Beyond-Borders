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
 * Changes system settings while the PC drives the phone and puts the user's own values back afterwards. The
 * originals of all [keys] go to [stash] before the first change, so a server that was killed before it could
 * restore them still restores the true originals on its next start.
 */
class StashedSettings(private val shell: Shell, private val stash: File, private val keys: List<String>) {
    fun put(key: String, value: String) {
        if (!stash.exists()) stash.writeText(keys.joinToString("\n") { "$it=${get(it)}" })
        shell.run("settings", "put", "system", key, value)
    }

    fun restore() {
        if (!stash.exists()) return
        stash.readLines().filter { '=' in it }.forEach { line ->
            val (key, value) = line.split('=', limit = 2)
            if (value == "null") shell.run("settings", "delete", "system", key)
            else shell.run("settings", "put", "system", key, value)
        }
        stash.delete()
    }

    fun get(key: String) = shell.run("settings", "get", "system", key).trim()
}

/** Puts the phone's mouse into a linear, low-gain mode while the PC drives it (see [StashedSettings]). */
class PointerSettings(shell: Shell, stash: File) {
    private val settings = StashedSettings(shell, stash, listOf(SPEED, ACCELERATION))

    fun apply() {
        settings.put(SPEED, MIN_SPEED)
        settings.put(ACCELERATION, "0")
    }

    fun restore() = settings.restore()

    companion object {
        const val SPEED = "pointer_speed"
        const val ACCELERATION = "mouse_pointer_acceleration_enabled"

        /** Lowest Android pointer speed: a gain under one pixel per count, so every PC pixel can be matched. */
        const val MIN_SPEED = "-7"
    }
}

/**
 * Turns the phone's screen with the phone when it lies turned on the desk, so the picture and the mouse arrow
 * stand upright for the user. Android draws the arrow upright on the screen and cannot turn it alone.
 * [turnTo] takes the turn the PC was told ([SetPhoneTurn], counted like Surface.ROTATION_*): it locks rotation
 * to that turn, and upright (0) gives back the user's own rotation settings. Apps that hold the screen upright
 * still do; the mouse follows either way, because the dispatcher reads the screen's live rotation.
 */
class ScreenRotation(shell: Shell, stash: File) {
    private val settings = StashedSettings(shell, stash, listOf(AUTO, USER))

    /** The turn the screen is kept in; 0 while the user's own settings are in charge. */
    @Volatile
    var turn = 0
        private set

    @Synchronized
    fun turnTo(turn: Int) {
        if (turn == 0) return restore()
        this.turn = turn
        settings.put(AUTO, "0")
        settings.put(USER, turn.toString())
    }

    /** Puts the lock back if something moved it, unless the user switched auto-rotate on. See [RotationKeeper]. */
    @Synchronized
    fun keep() {
        if (turn == 0 || settings.get(AUTO) != "0" || settings.get(USER) == turn.toString()) return
        settings.put(USER, turn.toString())
    }

    @Synchronized
    fun restore() {
        turn = 0
        settings.restore()
    }

    private companion object {
        const val AUTO = "accelerometer_rotation"
        const val USER = "user_rotation"
    }
}

/**
 * Keeps a lying phone's screen turned. When an app that only works upright turns the screen back, Android's own
 * navigation bar moves the rotation lock to upright with it (RotationButtonController), so leaving the app would
 * not turn the screen again. The lock is therefore checked a moment after every turn of the screen, and now and
 * then while the screen is not turned as it should be. Putting it back changes nothing while that app is open.
 * Reading a setting starts a process, so nothing is read while the screen is as it should be.
 */
class RotationKeeper(private val display: DisplaySize, private val rotation: ScreenRotation) {
    private var last: Int? = null
    private var due = emptyList<Long>()
    private var nextSlow = 0L

    /** Call a few times a second. */
    fun step(nowMs: Long) {
        val now = display.current()?.rotation ?: return
        if (last != null && now != last) due = CHECKS_MS.map { nowMs + it }
        last = now
        if (now == rotation.turn) nextSlow = nowMs + SLOW_MS
        if (nowMs < nextSlow && due.none { it <= nowMs }) return
        nextSlow = nowMs + SLOW_MS
        due = due.filter { it > nowMs }
        rotation.keep()
    }

    companion object {
        /** Android rewrites the lock shortly after the turn; the second look is for a slow phone. */
        val CHECKS_MS = listOf(500L, 2000L)
        const val SLOW_MS = 10_000L
        const val STEP_MS = 250L
    }
}
