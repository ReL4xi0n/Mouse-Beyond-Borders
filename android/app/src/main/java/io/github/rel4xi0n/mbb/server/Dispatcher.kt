package io.github.rel4xi0n.mbb.server

import io.github.rel4xi0n.mbb.server.hid.HidSink
import io.github.rel4xi0n.mbb.server.hid.MouseReports
import io.github.rel4xi0n.mbb.server.hid.keyboardReport
import io.github.rel4xi0n.mbb.server.protocol.ClipboardChunk
import io.github.rel4xi0n.mbb.server.protocol.EdgeHit
import io.github.rel4xi0n.mbb.server.protocol.EnterAt
import io.github.rel4xi0n.mbb.server.protocol.HideRuler
import io.github.rel4xi0n.mbb.server.protocol.KeyboardReport
import io.github.rel4xi0n.mbb.server.protocol.Message
import io.github.rel4xi0n.mbb.server.protocol.MouseButtons
import io.github.rel4xi0n.mbb.server.protocol.MouseMove
import io.github.rel4xi0n.mbb.server.protocol.MouseWheel
import io.github.rel4xi0n.mbb.server.protocol.PointerSpeed
import io.github.rel4xi0n.mbb.server.protocol.ReleaseAll
import io.github.rel4xi0n.mbb.server.protocol.SetPhoneEdge
import io.github.rel4xi0n.mbb.server.protocol.SetPhoneTurn
import io.github.rel4xi0n.mbb.server.protocol.ShowRuler
import io.github.rel4xi0n.mbb.server.protocol.Wake
import kotlin.math.roundToInt

/**
 * Turns PC messages into HID reports on the virtual mouse and keyboard.
 * [handle] returns a message for the PC when one is due: an [EdgeHit] when a move pushes out through the
 * watched edge (the one facing the monitor, set by [SetPhoneEdge]; top until then) while the cursor already
 * sits on it.
 *
 * The PC speaks in desk terms: its mouse moves, the phone side facing the monitor, positions along it. When the
 * screen's picture is turned on the desk (the phone lies turned, [SetPhoneTurn], and the screen did not follow,
 * or did without the phone turning) they are converted with [DeskTurn] against the screen's live rotation.
 */
class Dispatcher(
    private val mouse: HidSink,
    private val keyboard: HidSink,
    private val cursor: CursorLocator = CursorLocator { null },
    private val scaler: PointerScaler = PointerScaler(),
    private val display: DisplaySize = DisplaySize { null },
    private val clipboard: (ClipboardChunk) -> Unit = {},
    private val turnScreen: (Int) -> Unit = {},
    private val ruler: (ShowRuler?, Int) -> Unit = { _, _ -> },
    private val wake: () -> Unit,
) {
    private val mouseReports = MouseReports()
    private var watchedEdge = EdgeHit.TOP // desk terms
    private var bodyTurn = 0
    private var shownRuler: ShowRuler? = null

    fun handle(m: Message): Message? {
        when (m) {
            is MouseMove -> {
                val size = size()
                val q = DeskTurn.quarter(bodyTurn, size.rotation)
                val (dx, dy) = DeskTurn.toDisplay(q, m.dx.toInt(), m.dy.toInt())
                edgeHit(dx, dy, size, q)?.let { return it }
                val (cx, cy) = scaler.scale(dx, dy)
                if (cx != 0 || cy != 0) mouseReports.move(cx, cy).forEach(mouse::send)
            }
            is SetPhoneEdge -> watchedEdge = m.edge
            is SetPhoneTurn -> {
                bodyTurn = m.turn
                turnScreen(m.turn)
                shownRuler?.let { ruler(it, bodyTurn) }
            }
            is ShowRuler -> {
                shownRuler = m
                ruler(m, bodyTurn)
            }
            HideRuler -> {
                shownRuler = null
                ruler(null, bodyTurn)
            }
            is EnterAt -> enterAt(m.edge, m.along)
            is PointerSpeed -> scaler.speed = (m.permille / 1000.0).coerceIn(MIN_SPEED, MAX_SPEED)
            is MouseButtons -> mouse.send(mouseReports.buttons(m.mask))
            is MouseWheel -> mouseReports.wheel(m.vertical, m.horizontal).forEach(mouse::send)
            is KeyboardReport -> keyboard.send(keyboardReport(m.modifiers, m.usages))
            ReleaseAll -> releaseAll()
            Wake -> wake()
            is ClipboardChunk -> clipboard(m)
            else -> Unit // Ping is answered by the server; phone-to-PC messages never arrive here
        }
        return null
    }

    /** Lifts every button and key, so nothing stays held down on the phone. */
    fun releaseAll() {
        mouse.send(mouseReports.buttons(0))
        keyboard.send(keyboardReport(0, IntArray(6)))
    }

    /**
     * The return message if this move pushes out through the watched edge. The position is read before the
     * move lands ("already on the edge and still pushing out"), and only for moves pointing out of that edge.
     */
    private fun edgeHit(dx: Int, dy: Int, size: Size, q: Int): EdgeHit? {
        val edge = DeskTurn.edgeToDisplay(q, watchedEdge)
        val outward = when (edge) {
            EdgeHit.TOP -> dy < 0
            EdgeHit.BOTTOM -> dy > 0
            EdgeHit.LEFT -> dx < 0
            else -> dx > 0
        }
        if (!outward) return null
        val at = cursor.position() ?: return null
        val (w, h) = size
        val onEdge = when (edge) {
            EdgeHit.TOP -> at.y <= 0.5f
            EdgeHit.BOTTOM -> at.y >= h - 1.5f
            EdgeHit.LEFT -> at.x <= 0.5f
            else -> at.x >= w - 1.5f
        }
        if (!onEdge) return null
        val horizontal = edge == EdgeHit.TOP || edge == EdgeHit.BOTTOM
        val fraction = if (horizontal) at.x / (w - 1) else at.y / (h - 1)
        val along = (fraction * 1000).roundToInt().coerceIn(0, 1000)
        return EdgeHit(watchedEdge, DeskTurn.alongToDesk(q, edge, along))
    }

    /**
     * Moves the cursor onto [deskEdge] at [deskAlong] permille, overshooting outward so the screen clamps it onto
     * the edge.
     */
    private fun enterAt(deskEdge: Int, deskAlong: Int) {
        val at = cursor.position() ?: return
        val size = size()
        val (w, h) = size
        val q = DeskTurn.quarter(bodyTurn, size.rotation)
        val edge = DeskTurn.edgeToDisplay(q, deskEdge)
        val f = DeskTurn.alongToDisplay(q, deskEdge, deskAlong.coerceIn(0, 1000)) / 1000.0
        val (tx, ty) = when (edge) {
            EdgeHit.TOP -> f * (w - 1) to -OVERSHOOT_PX
            EdgeHit.BOTTOM -> f * (w - 1) to h - 1 + OVERSHOOT_PX
            EdgeHit.LEFT -> -OVERSHOOT_PX to f * (h - 1)
            else -> w - 1 + OVERSHOOT_PX to f * (h - 1)
        }
        mouseReports.move(scaler.countsFor(tx - at.x), scaler.countsFor(ty - at.y)).forEach(mouse::send)
    }

    private fun size(): Size = display.current() ?: DEFAULT_SIZE

    private companion object {
        /** Galaxy A54 portrait; used only if the display size cannot be read at all. */
        val DEFAULT_SIZE = Size(1080, 2340)
        const val OVERSHOOT_PX = 20.0
        const val MIN_SPEED = 0.1
        const val MAX_SPEED = 10.0
    }
}
