package io.github.rel4xi0n.mbb.server.protocol

import java.nio.ByteBuffer

object FrameWriter {
    fun encode(m: Message): ByteArray {
        val (type, payload) = when (m) {
            is MouseMove -> MessageType.MOUSE_MOVE to 4
            is MouseButtons -> MessageType.MOUSE_BUTTONS to 1
            is MouseWheel -> MessageType.MOUSE_WHEEL to 2
            is KeyboardReport -> MessageType.KEYBOARD to 1 + KeyboardReport.KEY_COUNT
            ReleaseAll -> MessageType.RELEASE_ALL to 0
            Wake -> MessageType.WAKE to 0
            is Ping -> MessageType.PING to 4
            is Pong -> MessageType.PONG to 4
            is PointerSpeed -> MessageType.POINTER_SPEED to 2
            is ScreenInfo -> MessageType.SCREEN_INFO to 5
            is EdgeHit -> MessageType.EDGE_HIT to 3
            is SetPhoneEdge -> MessageType.SET_PHONE_EDGE to 1
            is SetPhoneTurn -> MessageType.SET_PHONE_TURN to 1
            is ShowRuler -> MessageType.SHOW_RULER to 5
            HideRuler -> MessageType.HIDE_RULER to 0
            is SetGate -> MessageType.SET_GATE to 4
            is EnterAt -> MessageType.ENTER_AT to 3
            is PointTo -> MessageType.POINT_TO to 4
            is ClipboardChunk -> {
                require(m.data.size <= ClipboardChunk.MAX_DATA) { "clipboard chunk over ${ClipboardChunk.MAX_DATA} bytes" }
                MessageType.CLIPBOARD_CHUNK to 1 + m.data.size
            }
        }
        val b = ByteBuffer.allocate(3 + payload)
        b.putShort((1 + payload).toShort())
        b.put(type.toByte())
        when (m) {
            is MouseMove -> b.putShort(m.dx).putShort(m.dy)
            is MouseButtons -> b.put(m.mask.toByte())
            is MouseWheel -> b.put(m.vertical.toByte()).put(m.horizontal.toByte())
            is KeyboardReport -> {
                b.put(m.modifiers.toByte())
                m.usages.forEach { b.put(it.toByte()) }
            }
            is Ping -> b.putInt(m.seq.toInt())
            is Pong -> b.putInt(m.seq.toInt())
            is PointerSpeed -> b.putShort(m.permille.toShort())
            is ScreenInfo -> b.putShort(m.width.toShort()).putShort(m.height.toShort()).put(m.rotation.toByte())
            is EdgeHit -> b.put(m.edge.toByte()).putShort(m.along.toShort())
            is SetPhoneEdge -> b.put(m.edge.toByte())
            is SetPhoneTurn -> b.put(m.turn.toByte())
            is ShowRuler -> b.put(m.edge.toByte()).putShort(m.lengthTenthMm.toShort()).putShort(m.marker.toShort())
            is SetGate -> b.putShort(m.from.toShort()).putShort(m.to.toShort())
            is PointTo -> b.putShort(m.x.toShort()).putShort(m.y.toShort())
            is EnterAt -> b.put(m.edge.toByte()).putShort(m.along.toShort())
            is ClipboardChunk -> b.put(if (m.last) 1 else 0).put(m.data)
            ReleaseAll, Wake, HideRuler -> Unit
        }
        return b.array()
    }
}
