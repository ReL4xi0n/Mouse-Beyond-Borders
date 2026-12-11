package io.github.rel4xi0n.mbb.server

import android.net.LocalServerSocket
import io.github.rel4xi0n.mbb.server.hid.HidDescriptors
import io.github.rel4xi0n.mbb.server.protocol.FrameReader
import io.github.rel4xi0n.mbb.server.protocol.FrameWriter
import io.github.rel4xi0n.mbb.server.protocol.Message
import io.github.rel4xi0n.mbb.server.protocol.Ping
import io.github.rel4xi0n.mbb.server.protocol.Pong
import io.github.rel4xi0n.mbb.server.protocol.ScreenInfo
import io.github.rel4xi0n.mbb.server.uhid.UhidDevice
import java.io.InputStream
import java.io.OutputStream

/**
 * Input server. Started by the PC as the shell user:
 *   adb shell CLASSPATH=<apk> app_process / io.github.rel4xi0n.mbb.server.Server
 * Listens on the abstract unix socket "mbb" (reached through `adb forward`), never on the network.
 */
object Server {
    private const val SOCKET_NAME = "mbb"
    private const val MOUSE_PRODUCT_ID = 0x0001
    private const val KEYBOARD_PRODUCT_ID = 0x0002

    @JvmStatic
    fun main(args: Array<String>) {
        val serverSocket = LocalServerSocket(SOCKET_NAME)
        log("listening on @$SOCKET_NAME")
        while (true) {
            serverSocket.accept().use { client ->
                log("client connected")
                val mouse = UhidDevice("MBB Mouse", HidDescriptors.MOUSE, MOUSE_PRODUCT_ID)
                val keyboard = UhidDevice("MBB Keyboard", HidDescriptors.KEYBOARD, KEYBOARD_PRODUCT_ID)
                try {
                    val out = client.outputStream
                    screenInfo()?.let { send(out, it) }
                    serveOnce(client.inputStream, out, Dispatcher(mouse, keyboard, InputManagerCursorLocator(), ::wakeScreen))
                } catch (e: Exception) {
                    log("client error: $e")
                } finally {
                    mouse.close()
                    keyboard.close()
                    log("client gone, devices removed")
                }
            }
        }
    }

    /** Serves one client until its stream ends or fails, then releases every key and button. */
    fun serveOnce(input: InputStream, output: OutputStream, dispatcher: Dispatcher) {
        val reader = FrameReader(input)
        try {
            while (true) {
                val message = try {
                    reader.readNext()
                } catch (_: java.io.IOException) {
                    null
                } ?: break
                val reply = if (message is Ping) Pong(message.seq) else dispatcher.handle(message)
                reply?.let { send(output, it) }
            }
        } finally {
            dispatcher.releaseAll()
        }
    }

    private fun send(out: OutputStream, m: Message) {
        out.write(FrameWriter.encode(m))
        out.flush()
    }

    private fun wakeScreen() {
        // KEYCODE_WAKEUP (224) turns the screen on without toggling it off when it is already on.
        Runtime.getRuntime().exec(arrayOf("input", "keyevent", "224"))
    }

    /** Current display size from `wm size` (override size wins). Rotation comes in a later plan. */
    private fun screenInfo(): ScreenInfo? = try {
        val text = Runtime.getRuntime().exec(arrayOf("wm", "size")).inputStream.bufferedReader().readText()
        val match = Regex("""(\d+)x(\d+)""").findAll(text).lastOrNull()
        match?.let { ScreenInfo(it.groupValues[1].toInt(), it.groupValues[2].toInt(), 0) }
    } catch (e: Exception) {
        log("screen size unavailable: $e")
        null
    }

    private fun log(msg: String) = println("[mbb] $msg")
}
