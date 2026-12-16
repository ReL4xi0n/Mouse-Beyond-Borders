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
import io.github.rel4xi0n.mbb.server.protocol.PointTo
import io.github.rel4xi0n.mbb.server.protocol.PointerSpeed
import io.github.rel4xi0n.mbb.server.protocol.ReleaseAll
import io.github.rel4xi0n.mbb.server.protocol.SetGate
import io.github.rel4xi0n.mbb.server.protocol.SetPhoneEdge
import io.github.rel4xi0n.mbb.server.protocol.SetPhoneTurn
import io.github.rel4xi0n.mbb.server.protocol.ShowRuler
import io.github.rel4xi0n.mbb.server.protocol.Wake
import kotlin.math.roundToInt

/**
 * Turns PC messages into HID reports on the virtual mouse and keyboard.
 * [handle] returns a message for the PC when one is due: an [EdgeHit] when a move pushes out through the
 * watched edge (the one facing the monitor, set by [SetPhoneEdge]; top until then) while the cursor already
 * sits on it, inside the gate ([SetGate], the whole edge until then); a [SetGate] when the mouse dragged the gate on
 * the phone's ruler.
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
    private val ruler: (RulerView?) -> Unit = {},
    private val nowMs: () -> Long = { System.nanoTime() / 1_000_000 },
    private val wake: () -> Unit,
) {
    private val mouseReports = MouseReports()
    private var watchedEdge = EdgeHit.TOP // desk terms
    private var bodyTurn = 0
    private var shownRuler: ShowRuler? = null
    private val handle = GateHandle()
    private var here = false // the PC's mouse is on the phone
    private var buttons = 0
    private var leftIsOurs = false // pressed on the ruler: the apps below never see it

    /** The last [PointTo], in pixels, while the cursor is still meant to be there; and when it was asked for. */
    private var point: CursorPos? = null
    private var pointedAt = 0L

    fun handle(m: Message): Message? {
        when (m) {
            is PointTo -> return pointTo(m)
            is MouseMove -> {
                point = null
                val size = size()
                val q = DeskTurn.quarter(bodyTurn, size.rotation)
                val (dx, dy) = DeskTurn.toDisplay(q, m.dx.toInt(), m.dy.toInt())
                if (!handle.isHeld) edgeHit(dx, dy, size, q)?.let { return it }
                val (cx, cy) = scaler.scale(dx, dy)
                if (cx != 0 || cy != 0) mouseReports.move(cx, cy).forEach(mouse::send)
                if (handle.isHeld) return dragGate(m.dx * scaler.speed, m.dy * scaler.speed, size, q)
            }
            is SetPhoneEdge -> watchedEdge = m.edge
            is SetPhoneTurn -> {
                bodyTurn = m.turn
                turnScreen(m.turn)
                showRuler()
            }
            is ShowRuler -> {
                shownRuler = m
                showRuler()
            }
            HideRuler -> {
                shownRuler = null
                handle.release()
                ruler(null)
            }
            is SetGate -> if (!handle.isHeld) {
                handle.gate = Gate(m.from.toDouble(), m.to.toDouble())
                showRuler()
            }
            is EnterAt -> {
                here = true
                point = null
                showRuler()
                enterAt(m.edge, m.along)
            }
            is PointerSpeed -> scaler.speed = (m.permille / 1000.0).coerceIn(MIN_SPEED, MAX_SPEED)
            is MouseButtons -> return pressed(m.mask)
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
        here = false
        point = null
        buttons = 0
        leftIsOurs = false
        handle.release()
        showRuler()
        mouse.send(mouseReports.buttons(0))
        keyboard.send(keyboardReport(0, IntArray(6)))
    }

    private fun showRuler() {
        val shown = shownRuler ?: return
        ruler(RulerView(shown, handle.gate, bodyTurn, here))
    }

    private fun pressed(mask: Int): Message? {
        val before = handle.gate
        val wasDown = buttons and LEFT != 0
        val isDown = mask and LEFT != 0
        if (mask and buttons.inv() != 0) settle()
        buttons = mask
        if (isDown && !wasDown) leftIsOurs = takeRuler()
        if (!isDown) {
            leftIsOurs = false
            handle.release()
        }
        mouse.send(mouseReports.buttons(if (leftIsOurs) mask and LEFT.inv() else mask))
        return gateIfChanged(before)
    }

    /** Takes hold of the ruler if the cursor is on it. */
    private fun takeRuler(): Boolean {
        val shown = shownRuler ?: return false
        val at = cursor.position() ?: return false
        val size = size()
        val q = DeskTurn.quarter(bodyTurn, size.rotation)
        val edge = DeskTurn.edgeToDisplay(q, shown.edge)
        val mm = shown.lengthTenthMm / 10.0
        val inward = when (edge) {
            EdgeHit.TOP -> at.y
            EdgeHit.BOTTOM -> size.height - 1 - at.y
            EdgeHit.LEFT -> at.x
            else -> size.width - 1 - at.x
        }
        if (inward > PhoneRuler.STRIP_MM * edgePx(size, edge) / mm) return false
        handle.press(alongDesk(at, size, q, edge) * mm / 1000, mm, nowMs())
        return true
    }

    /**
     * Follows the mouse itself: the cursor has not moved yet when its reports have just been sent, so reading it
     * would leave the gate one move behind.
     */
    private fun dragGate(deskDx: Double, deskDy: Double, size: Size, q: Int): Message? {
        val shown = shownRuler ?: return null
        val before = handle.gate
        val by = if (isHorizontal(shown.edge)) deskDx else deskDy
        val pxPerMm = edgePx(size, DeskTurn.edgeToDisplay(q, shown.edge)) / (shown.lengthTenthMm / 10.0)
        handle.move(by / pxPerMm)
        return gateIfChanged(before)
    }

    private fun pointTo(m: PointTo): Message? {
        val size = size()
        val to = CursorPos(
            m.x.toFloat() / PointTo.END * (size.width - 1),
            m.y.toFloat() / PointTo.END * (size.height - 1),
        )
        // A report takes a moment to land. Until then the cursor still reads as where it was, and counting from there
        // would make the same way twice.
        val from = point?.takeIf { nowMs() - pointedAt < LANDS_MS } ?: cursor.position() ?: return null
        go(from, to)
        val before = point
        point = to
        pointedAt = nowMs()
        if (!here) {
            here = true
            showRuler()
        }
        if (!handle.isHeld || before == null) return null
        val q = DeskTurn.quarter(bodyTurn, size.rotation)
        val (dx, dy) = DeskTurn.toDesk(q, (to.x - before.x).roundToInt(), (to.y - before.y).roundToInt())
        return dragGate(dx.toDouble(), dy.toDouble(), size, q)
    }

    /** Before a press: makes up for what the last way to the point fell short, if it has landed by now. */
    private fun settle() {
        val to = point ?: return
        if (nowMs() - pointedAt < LANDS_MS) return
        go(cursor.position() ?: return, to)
    }

    private fun go(from: CursorPos, to: CursorPos) =
        mouseReports.move(scaler.countsFor((to.x - from.x).toDouble()), scaler.countsFor((to.y - from.y).toDouble()))
            .forEach(mouse::send)

    private fun gateIfChanged(before: Gate): Message? {
        val gate = handle.gate
        if (gate == before) return null
        showRuler()
        return SetGate(gate.from.roundToInt(), gate.to.roundToInt())
    }

    private fun isHorizontal(edge: Int) = edge == EdgeHit.TOP || edge == EdgeHit.BOTTOM

    private fun edgePx(size: Size, screenEdge: Int) = if (isHorizontal(screenEdge)) size.width else size.height

    /** Where the cursor is along [screenEdge], in permille as seen from the desk. */
    private fun alongDesk(at: CursorPos, size: Size, q: Int, screenEdge: Int): Int {
        val fraction = if (isHorizontal(screenEdge)) at.x / (size.width - 1) else at.y / (size.height - 1)
        return DeskTurn.alongToDesk(q, screenEdge, (fraction * 1000).roundToInt().coerceIn(0, 1000))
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
        val along = alongDesk(at, size, q, edge)
        // Beside the gate the edge is just an edge: the cursor slides along it.
        return if (along in handle.gate) EdgeHit(watchedEdge, along) else null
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

        /** A report has surely moved the cursor after this long. */
        const val LANDS_MS = 60L
        const val LEFT = 1
        const val MIN_SPEED = 0.1
        const val MAX_SPEED = 10.0
    }
}
