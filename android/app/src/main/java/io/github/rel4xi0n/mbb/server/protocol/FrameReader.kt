package io.github.rel4xi0n.mbb.server.protocol

import java.io.DataInputStream
import java.io.EOFException
import java.io.InputStream
import java.nio.ByteBuffer

/** Frame = u16 length (of type + payload) | u8 type | payload, big-endian. Unknown types are skipped. */
class FrameReader(input: InputStream) {
    private val input = DataInputStream(input)

    /** True when more bytes can be read without blocking: another frame has already arrived. */
    fun hasBuffered(): Boolean = try {
        input.available() > 0
    } catch (_: java.io.IOException) {
        false
    }

    /** Next known message, or null at end of stream. */
    fun readNext(): Message? {
        while (true) {
            val length = try {
                input.readUnsignedShort()
            } catch (_: EOFException) {
                return null
            }
            if (length == 0) continue
            val body = ByteArray(length)
            try {
                input.readFully(body)
            } catch (_: EOFException) {
                return null
            }
            decode(body)?.let { return it }
        }
    }

    private fun decode(body: ByteArray): Message? {
        val type = body[0].toInt() and 0xFF
        val p = ByteBuffer.wrap(body, 1, body.size - 1)
        return try {
            when (type) {
                MessageType.MOUSE_MOVE -> MouseMove(p.short, p.short)
                MessageType.MOUSE_BUTTONS -> MouseButtons(p.get().toInt() and 0xFF)
                MessageType.MOUSE_WHEEL -> MouseWheel(p.get().toInt(), p.get().toInt())
                MessageType.KEYBOARD -> {
                    val modifiers = p.get().toInt() and 0xFF
                    KeyboardReport(modifiers, IntArray(KeyboardReport.KEY_COUNT) { p.get().toInt() and 0xFF })
                }
                MessageType.RELEASE_ALL -> ReleaseAll
                MessageType.WAKE -> Wake
                MessageType.PING -> Ping(p.int.toLong() and 0xFFFF_FFFFL)
                MessageType.POINTER_SPEED -> PointerSpeed(p.short.toInt() and 0xFFFF)
                MessageType.PONG ->Pong(p.int.toLong() and 0xFFFF_FFFFL)
                MessageType.SCREEN_INFO -> ScreenInfo(
                    p.short.toInt() and 0xFFFF,
                    p.short.toInt() and 0xFFFF,
                    p.get().toInt() and 0xFF,
                )
                MessageType.EDGE_HIT -> EdgeHit(p.get().toInt() and 0xFF, p.short.toInt() and 0xFFFF)
                MessageType.SET_PHONE_EDGE -> SetPhoneEdge(p.get().toInt() and 0xFF)
                MessageType.SET_PHONE_TURN -> SetPhoneTurn(p.get().toInt() and 0x03)
                MessageType.SHOW_RULER -> ShowRuler(
                    p.get().toInt() and 0xFF,
                    p.short.toInt() and 0xFFFF,
                    p.short.toInt() and 0xFFFF,
                )
                MessageType.SET_GATE -> SetGate(p.short.toInt() and 0xFFFF, p.short.toInt() and 0xFFFF)
                MessageType.POINT_TO -> PointTo(p.short.toInt() and 0xFFFF, p.short.toInt() and 0xFFFF)
                MessageType.HIDE_RULER -> HideRuler
                MessageType.ENTER_AT -> EnterAt(p.get().toInt() and 0xFF, p.short.toInt() and 0xFFFF)
                MessageType.CLIPBOARD_CHUNK -> {
                    val last = (p.get().toInt() and 1) != 0
                    ClipboardChunk(last, ByteArray(p.remaining()).also { p.get(it) })
                }
                else -> null
            }
        } catch (_: java.nio.BufferUnderflowException) {
            null // payload too short for its type: skip like an unknown frame
        }
    }
}
