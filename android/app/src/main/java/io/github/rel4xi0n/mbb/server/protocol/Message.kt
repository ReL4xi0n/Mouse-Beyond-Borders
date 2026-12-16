package io.github.rel4xi0n.mbb.server.protocol

/** Wire messages. Must stay in step with pc/src/Mbb.Core/Protocol/Messages.cs. */
sealed interface Message

object MessageType {
    const val MOUSE_MOVE = 0x01
    const val MOUSE_BUTTONS = 0x02
    const val MOUSE_WHEEL = 0x03
    const val KEYBOARD = 0x04
    const val RELEASE_ALL = 0x05
    const val WAKE = 0x06
    const val PING = 0x07
    const val POINTER_SPEED = 0x08
    const val CLIPBOARD_CHUNK = 0x09 // both directions
    const val SET_PHONE_EDGE = 0x0A
    const val ENTER_AT = 0x0B
    const val SET_PHONE_TURN = 0x0C
    const val SHOW_RULER = 0x0D
    const val HIDE_RULER = 0x0E
    const val SET_GATE = 0x0F // both directions
    const val POINT_TO = 0x10
    const val PONG = 0x81
    const val SCREEN_INFO = 0x82
    const val EDGE_HIT = 0x83
}

data class MouseMove(val dx: Short, val dy: Short) : Message

/** bit0 left, bit1 right, bit2 middle, bit3 back, bit4 forward. */
data class MouseButtons(val mask: Int) : Message

/** Notches. vertical: + = up, horizontal: + = right. */
data class MouseWheel(val vertical: Int, val horizontal: Int) : Message

/** HID boot keyboard report: modifier bits and six usages (0 = empty). */
class KeyboardReport(val modifiers: Int, val usages: IntArray) : Message {
    init {
        require(usages.size == KEY_COUNT) { "keyboard report needs $KEY_COUNT usages" }
    }

    override fun equals(other: Any?) =
        other is KeyboardReport && other.modifiers == modifiers && other.usages.contentEquals(usages)

    override fun hashCode() = 31 * modifiers + usages.contentHashCode()

    override fun toString() = "KeyboardReport(modifiers=$modifiers, usages=${usages.contentToString()})"

    companion object {
        const val KEY_COUNT = 6
    }
}

data object ReleaseAll : Message

data object Wake : Message

/** seq is an unsigned 32-bit value held in a Long. */
data class Ping(val seq: Long) : Message

data class Pong(val seq: Long) : Message

/** Phone pixels per PC pixel, in thousandths (1000 = the phone cursor moves exactly as far as the PC's). */
data class PointerSpeed(val permille: Int) : Message

/** rotation 0..3 as Surface.ROTATION_*. */
data class ScreenInfo(val width: Int, val height: Int, val rotation: Int) : Message

/** Put the phone cursor on [edge] at [along] permille (as in [EdgeHit]). */
data class EnterAt(val edge: Int, val along: Int) : Message

/** The phone edge that faces the monitor: pushing out through it returns to the PC. */
data class SetPhoneEdge(val edge: Int) : Message

/**
 * How the phone lies on the desk: quarter turns counterclockwise (0 upright, 1 top pointing left, 2 upside
 * down, 3 top pointing right). [SetPhoneEdge], [EnterAt], [EdgeHit] and mouse moves are all in desk terms.
 */
data class SetPhoneTurn(val turn: Int) : Message

/**
 * Draw the phone's own ruler along its [edge] (desk terms), which is [lengthTenthMm] tenths of a millimetre long,
 * with a mark at [marker] permille: where the PC's pointer would come out. While it is shown, the mouse drags the
 * gate there.
 */
data class ShowRuler(val edge: Int, val lengthTenthMm: Int, val marker: Int = NO_MARKER) : Message {
    companion object {
        const val NO_MARKER = 0xFFFF
    }
}

data object HideRuler : Message

/**
 * The stretch of the watched edge, in permille, through which the cursor comes and goes. From the PC: use it. To the
 * PC: the user dragged it there.
 */
data class SetGate(val from: Int, val to: Int) : Message

/**
 * Put the cursor at this point of the screen as it is shown: 0 is the left or top end, [END] the right or bottom one.
 */
data class PointTo(val x: Int, val y: Int) : Message {
    companion object {
        const val END = 0xFFFF
    }
}

/** A piece of UTF-8 clipboard text, either direction; [last] completes the text. */
class ClipboardChunk(val last: Boolean, val data: ByteArray) : Message {
    override fun equals(other: Any?) = other is ClipboardChunk && other.last == last && other.data.contentEquals(data)

    override fun hashCode() = 31 * last.hashCode() + data.contentHashCode()

    override fun toString() = "ClipboardChunk(last=$last, ${data.size} bytes)"

    companion object {
        const val MAX_DATA = 60_000
    }
}

/**
 * The cursor was pushed out through the watched edge: the PC takes control back.
 * [along] is the permille position along that edge, left to right or top to bottom.
 */
data class EdgeHit(val edge: Int, val along: Int) : Message {
    companion object {
        const val TOP = 0
        const val BOTTOM = 1
        const val LEFT = 2
        const val RIGHT = 3
    }
}
