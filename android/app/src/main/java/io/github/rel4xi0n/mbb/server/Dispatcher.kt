package io.github.rel4xi0n.mbb.server

import io.github.rel4xi0n.mbb.server.hid.HidSink
import io.github.rel4xi0n.mbb.server.hid.MouseReports
import io.github.rel4xi0n.mbb.server.hid.keyboardReport
import io.github.rel4xi0n.mbb.server.protocol.EdgeHit
import io.github.rel4xi0n.mbb.server.protocol.KeyboardReport
import io.github.rel4xi0n.mbb.server.protocol.Message
import io.github.rel4xi0n.mbb.server.protocol.MouseButtons
import io.github.rel4xi0n.mbb.server.protocol.MouseMove
import io.github.rel4xi0n.mbb.server.protocol.MouseWheel
import io.github.rel4xi0n.mbb.server.protocol.PointerSpeed
import io.github.rel4xi0n.mbb.server.protocol.ReleaseAll
import io.github.rel4xi0n.mbb.server.protocol.Wake
import kotlin.math.roundToInt

/**
 * Turns PC messages into HID reports on the virtual mouse and keyboard.
 * [handle] returns a message for the PC when one is due: an [EdgeHit] when an upward move arrives while
 * the cursor already sits on the top edge (the edge that faces the monitor).
 */
class Dispatcher(
    private val mouse: HidSink,
    private val keyboard: HidSink,
    private val cursor: CursorLocator = CursorLocator { null },
    private val scaler: PointerScaler = PointerScaler(),
    private val wake: () -> Unit,
) {
    private val mouseReports = MouseReports()

    fun handle(m: Message): Message? {
        when (m) {
            is MouseMove -> {
                // Position read before this move lands: "already on the edge and still pushing out".
                val at = if (m.dy < 0) cursor.position() else null
                if (at != null && at.y <= 0.5f) {
                    val along = (at.x / (PROVISIONAL_WIDTH - 1) * 1000).roundToInt().coerceIn(0, 1000)
                    return EdgeHit(EdgeHit.TOP, along)
                }
                val (cx, cy) = scaler.scale(m.dx.toInt(), m.dy.toInt())
                if (cx != 0 || cy != 0) mouseReports.move(cx, cy).forEach(mouse::send)
            }
            is PointerSpeed -> scaler.speed = (m.permille / 1000.0).coerceIn(MIN_SPEED, MAX_SPEED)
            is MouseButtons -> mouse.send(mouseReports.buttons(m.mask))
            is MouseWheel -> mouseReports.wheel(m.vertical, m.horizontal).forEach(mouse::send)
            is KeyboardReport -> keyboard.send(keyboardReport(m.modifiers, m.usages))
            ReleaseAll -> releaseAll()
            Wake -> wake()
            else -> Unit // Ping is answered by the server; phone-to-PC messages never arrive here
        }
        return null
    }

    /** Lifts every button and key, so nothing stays held down on the phone. */
    fun releaseAll() {
        mouse.send(mouseReports.buttons(0))
        keyboard.send(keyboardReport(0, IntArray(6)))
    }

    private companion object {
        /** Until the live display size arrives (plan task 2). */
        const val PROVISIONAL_WIDTH = 1080f
        const val MIN_SPEED = 0.1
        const val MAX_SPEED = 10.0
    }
}
