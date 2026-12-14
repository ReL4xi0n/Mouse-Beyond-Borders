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

/** The cursor was pushed against a screen edge (x, y in phone pixels): the PC takes control back. */
data class EdgeHit(val edge: Int, val x: Int, val y: Int) : Message {
    companion object {
        const val TOP = 0
        const val BOTTOM = 1
        const val LEFT = 2
        const val RIGHT = 3
    }
}
