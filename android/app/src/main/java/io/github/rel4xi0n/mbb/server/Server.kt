package io.github.rel4xi0n.mbb.server

import android.net.LocalServerSocket
import io.github.rel4xi0n.mbb.server.hid.HidDescriptors
import io.github.rel4xi0n.mbb.server.hid.MouseReports
import io.github.rel4xi0n.mbb.server.protocol.ClipboardChunk
import io.github.rel4xi0n.mbb.server.protocol.FrameReader
import io.github.rel4xi0n.mbb.server.protocol.FrameWriter
import io.github.rel4xi0n.mbb.server.protocol.Message
import io.github.rel4xi0n.mbb.server.protocol.Ping
import io.github.rel4xi0n.mbb.server.protocol.Pong
import io.github.rel4xi0n.mbb.server.protocol.ScreenInfo
import io.github.rel4xi0n.mbb.server.uhid.UhidDevice
import io.github.rel4xi0n.mbb.server.clipboard.ClipboardSync
import io.github.rel4xi0n.mbb.server.clipboard.ShellClipboard
import io.github.rel4xi0n.mbb.server.protocol.MouseMove
import io.github.rel4xi0n.mbb.server.screen.ScreenServer
import java.io.BufferedInputStream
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

    private const val MOUSE_NAME = "MBB Mouse"

    /** Written by [PointerSettings] before it changes anything; shell can write here. */
    private val POINTER_STASH = java.io.File("/data/local/tmp/mbb-pointer-settings")
    private val ROTATION_STASH = java.io.File("/data/local/tmp/mbb-rotation-settings")

    /** Pixels per count measured on a Galaxy A54 in the tuned mode, for when calibration fails. */
    private const val FALLBACK_PIXELS_PER_COUNT = 0.042

    /** Clipboard text goes out in 16 kB pieces, one per 80 ms (about 200 kB/s). */
    private const val CLIPBOARD_CHUNK = 16_000
    private const val CLIPBOARD_PACE_MS = 80L

    @JvmStatic
    fun main(args: Array<String>) {
        val pointer = PointerSettings(Shell.SYSTEM, POINTER_STASH)
        pointer.restore() // a previous server may have been killed before it could
        val rotation = ScreenRotation(Shell.SYSTEM, ROTATION_STASH)
        rotation.restore()
        ScreenServer(DisplayManagerDisplaySize(null), ::log).start()
        val serverSocket = LocalServerSocket(SOCKET_NAME)
        log("listening on @$SOCKET_NAME")
        while (true) {
            serverSocket.accept().use { client ->
                log("client connected")
                val mouse = UhidDevice(MOUSE_NAME, HidDescriptors.MOUSE, MOUSE_PRODUCT_ID)
                val keyboard = UhidDevice("MBB Keyboard", HidDescriptors.KEYBOARD, KEYBOARD_PRODUCT_ID)
                try {
                    pointer.apply()
                    val screen = screenInfo()
                    val cursor = InputManagerCursorLocator()
                    val scaler = PointerScaler(measureGain(mouse, cursor, screen?.width ?: 1080))
                    val out = client.outputStream
                    screen?.let { send(out, it) }
                    val display = DisplayManagerDisplaySize(screen?.let { Size(it.width, it.height) })
                    val phoneRuler = PhoneRuler(display, cursor, ::log).also { ruler = it }
                    keeper = keepRotation(RotationKeeper(display, rotation))
                    val phoneClipboard = ShellClipboard(::log)
                    var outgoing = 0
                    val sync = ClipboardSync(
                        send = { m ->
                            try { send(out, m) } catch (e: java.io.IOException) { /* the client is going; serveOnce sees it */ }
                            if (m is ClipboardChunk) {
                                outgoing += m.data.size
                                if (m.last) log("clipboard → PC ($outgoing bytes)").also { outgoing = 0 }
                                // Paced, so pongs and edge hits never queue behind a long text on a slow link.
                                else Thread.sleep(CLIPBOARD_PACE_MS)
                            }
                        },
                        write = { text ->
                            phoneClipboard.write(text)
                            log("clipboard ← PC (${text.toByteArray().size} bytes)")
                        },
                        chunkSize = CLIPBOARD_CHUNK,
                    )
                    clipboard = phoneClipboard
                    // Read and send on our own thread: the listener runs on a binder thread, and sending is paced.
                    val clipboardThread = java.util.concurrent.Executors.newSingleThreadExecutor { r ->
                        Thread(r, "mbb-clipboard-send").apply { isDaemon = true }
                    }
                    clipboardSender = clipboardThread
                    phoneClipboard.listen { clipboardThread.execute { sync.onLocal(phoneClipboard.read()) } }
                    val dispatcher = Dispatcher(mouse, keyboard, cursor, scaler, display, sync::onRemote, rotation::turnTo, phoneRuler::show, wake = ::wakeScreen)
                    serveOnce(client.inputStream, out, dispatcher)
                } catch (e: Exception) {
                    log("client error: $e")
                } finally {
                    clipboard?.close()
                    clipboard = null
                    clipboardSender?.shutdownNow()
                    clipboardSender = null
                    mouse.close()
                    keyboard.close()
                    pointer.restore()
                    ruler?.close()
                    ruler = null
                    keeper?.interrupt()
                    keeper = null
                    rotation.restore()
                    log("client gone, devices removed, pointer and rotation settings restored")
                }
            }
        }
    }

    /**
     * Waits for Android to pick up the new mouse with a flat curve (both land asynchronously), then
     * measures its pixels per count on the real cursor.
     */
    private fun measureGain(mouse: UhidDevice, cursor: CursorLocator, screenWidth: Int): Double {
        val flat = (1..30).any {
            val curve = try {
                MouseCurve.flatGain(Shell.SYSTEM.run("dumpsys", "input"), MOUSE_NAME)
            } catch (e: Exception) {
                null
            }
            curve != null || run { Thread.sleep(100); false }
        }
        if (!flat) log("flat mouse curve not seen; calibrating anyway")

        val reports = MouseReports()
        val measured = try {
            GainCalibrator(
                screenWidth = screenWidth,
                move = { counts -> reports.move(counts, 0).forEach(mouse::send) },
                position = cursor::position,
            ).measure()
        } catch (e: Exception) {
            log("calibration failed: $e")
            null
        }
        return (measured ?: FALLBACK_PIXELS_PER_COUNT).also {
            log(if (measured != null) "mouse gain $it px/count (measured)" else "mouse gain unknown, using $it px/count")
        }
    }

    /** Serves one client until its stream ends or fails, then releases every key and button. */
    fun serveOnce(input: InputStream, output: OutputStream, dispatcher: Dispatcher) {
        val reader = FrameReader(BufferedInputStream(input))
        fun next(): Message? = try {
            reader.readNext()
        } catch (_: java.io.IOException) {
            null
        }

        var held: Message? = null
        try {
            while (true) {
                var message = held ?: next() ?: break
                held = null
                if (message is MouseMove) {
                    // Moves that queued up (after a Wi-Fi stall) become one move: one report, no burst.
                    var dx = message.dx.toInt()
                    var dy = message.dy.toInt()
                    while (reader.hasBuffered()) {
                        val following = next() ?: break
                        if (following !is MouseMove || !fitsShort(dx + following.dx) || !fitsShort(dy + following.dy)) {
                            held = following
                            break
                        }
                        dx += following.dx
                        dy += following.dy
                    }
                    message = MouseMove(dx.toShort(), dy.toShort())
                }
                val reply = if (message is Ping) Pong(message.seq) else dispatcher.handle(message)
                reply?.let { send(output, it) }
            }
        } finally {
            dispatcher.releaseAll()
        }
    }

    private fun fitsShort(v: Int) = v in Short.MIN_VALUE..Short.MAX_VALUE

    private var ruler: PhoneRuler? = null
    private var keeper: Thread? = null

    private fun keepRotation(keeper: RotationKeeper) = Thread({
        try {
            while (true) {
                Thread.sleep(RotationKeeper.STEP_MS)
                keeper.step(android.os.SystemClock.uptimeMillis())
            }
        } catch (_: InterruptedException) {
            // the client is gone
        } catch (e: Exception) {
            log("rotation keeper stopped: $e")
        }
    }, "mbb-rotation").apply { isDaemon = true; start() }

    private var clipboard: ShellClipboard? = null
    private var clipboardSender: java.util.concurrent.ExecutorService? = null

    /** Replies (link thread) and clipboard changes (listener thread) share the stream: one frame at a time. */
    private fun send(out: OutputStream, m: Message) {
        val frame = FrameWriter.encode(m)
        synchronized(out) {
            out.write(frame)
            out.flush()
        }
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
