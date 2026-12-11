package io.github.rel4xi0n.mbb.server

import io.github.rel4xi0n.mbb.server.hid.HidSink
import io.github.rel4xi0n.mbb.server.hid.MouseReports
import io.github.rel4xi0n.mbb.server.hid.keyboardReport
import io.github.rel4xi0n.mbb.server.protocol.KeyboardReport
import io.github.rel4xi0n.mbb.server.protocol.Message
import io.github.rel4xi0n.mbb.server.protocol.MouseButtons
import io.github.rel4xi0n.mbb.server.protocol.MouseMove
import io.github.rel4xi0n.mbb.server.protocol.MouseWheel
import io.github.rel4xi0n.mbb.server.protocol.ReleaseAll
import io.github.rel4xi0n.mbb.server.protocol.Wake

/** Turns PC messages into HID reports on the virtual mouse and keyboard. */
class Dispatcher(
    private val mouse: HidSink,
    private val keyboard: HidSink,
    private val wake: () -> Unit,
) {
    private val mouseReports = MouseReports()

    fun handle(m: Message) {
        when (m) {
            is MouseMove -> mouseReports.move(m.dx.toInt(), m.dy.toInt()).forEach(mouse::send)
            is MouseButtons -> mouse.send(mouseReports.buttons(m.mask))
            is MouseWheel -> mouseReports.wheel(m.vertical, m.horizontal).forEach(mouse::send)
            is KeyboardReport -> keyboard.send(keyboardReport(m.modifiers, m.usages))
            ReleaseAll -> releaseAll()
            Wake -> wake()
            else -> Unit // Ping is answered by the server; phone-to-PC messages never arrive here
        }
    }

    /** Lifts every button and key, so nothing stays held down on the phone. */
    fun releaseAll() {
        mouse.send(mouseReports.buttons(0))
        keyboard.send(keyboardReport(0, IntArray(6)))
    }
}
