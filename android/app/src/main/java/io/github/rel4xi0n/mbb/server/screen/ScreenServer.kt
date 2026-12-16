package io.github.rel4xi0n.mbb.server.screen

import android.hardware.display.DisplayManager
import android.hardware.display.VirtualDisplay
import android.media.MediaCodec
import android.media.MediaCodecInfo
import android.media.MediaFormat
import android.net.LocalServerSocket
import android.net.LocalSocket
import android.view.Surface
import io.github.rel4xi0n.mbb.server.DisplaySize
import io.github.rel4xi0n.mbb.server.Size
import java.io.BufferedOutputStream
import java.io.DataInputStream
import java.io.IOException

/**
 * Sends the phone's picture to whoever connects to the abstract socket "mbb-screen", for as long as they stay
 * connected; nothing is captured otherwise. The client starts with u16 longest side | u32 bits per second, then sends
 * one byte for every data packet it has taken. Its own socket, so pictures never queue before the mouse.
 *
 * Windows that forbid screenshots (banking apps, passwords) come out black, as in any recording.
 */
class ScreenServer(private val display: DisplaySize, private val log: (String) -> Unit) {
    fun start() {
        Thread({
            try {
                val server = LocalServerSocket(SOCKET_NAME)
                while (true) {
                    val client = server.accept()
                    // Not one after the other: a new window's picture must not wait for the old one to be noticed gone.
                    Thread({ serve(client) }, "mbb-screen").apply { isDaemon = true; start() }
                }
            } catch (e: Throwable) {
                log("screen unavailable: $e") // the mouse and keyboard go on without it
            }
        }, "mbb-screen-accept").apply { isDaemon = true; start() }
    }

    private fun serve(client: LocalSocket) {
        val window = FrameWindow(MAX_ON_THE_WAY)
        try {
            client.use {
                val input = DataInputStream(client.inputStream)
                val maxSide = input.readUnsignedShort().coerceIn(160, 4096)
                val bitRate = input.readInt().coerceIn(200_000, 50_000_000)
                Thread({
                    try {
                        while (input.read() >= 0) window.taken()
                    } catch (_: IOException) {
                        // gone
                    }
                    window.close()
                }, "mbb-screen-taken").apply { isDaemon = true; start() }

                val packets = PacketWriter(BufferedOutputStream(client.outputStream, 64 * 1024))
                log("screen: client connected")
                while (!window.closed) {
                    val size = display.current() ?: throw IllegalStateException("screen size unknown")
                    record(size, maxSide, bitRate, packets, window)
                }
            }
        } catch (_: IOException) {
            // the PC closed the picture
        } catch (e: Throwable) {
            log("screen failed: ${e.stackTraceToString()}")
        } finally {
            window.close()
            log("screen: client gone")
        }
    }

    /** Records until the client leaves or the screen turns: a video cannot change its size. */
    private fun record(size: Size, maxSide: Int, bitRate: Int, packets: PacketWriter, window: FrameWindow) {
        val (width, height) = videoSize(size, maxSide)
        val codec = MediaCodec.createEncoderByType(MediaFormat.MIMETYPE_VIDEO_AVC)
        var surface: Surface? = null
        var mirror: VirtualDisplay? = null
        try {
            codec.configure(format(width, height, bitRate), null, null, MediaCodec.CONFIGURE_FLAG_ENCODE)
            surface = codec.createInputSurface()
            mirror = mirror(width, height, surface)
            codec.start()
            packets.size(width, height)

            val info = MediaCodec.BufferInfo()
            var bytes = ByteArray(0)
            var checkedAt = System.nanoTime()
            while (!window.closed) {
                if (System.nanoTime() - checkedAt > SCREEN_CHECK_NS) {
                    if (display.current() != size) return
                    checkedAt = System.nanoTime()
                }
                if (!window.waitForRoom(50)) continue
                val index = codec.dequeueOutputBuffer(info, 50_000)
                if (index < 0) continue
                if (info.size > 0) {
                    if (bytes.size < info.size) bytes = ByteArray(info.size * 3 / 2)
                    codec.getOutputBuffer(index)!!.apply { position(info.offset); get(bytes, 0, info.size) }
                }
                codec.releaseOutputBuffer(index, false)
                if (info.size > 0) {
                    window.sent()
                    packets.data(bytes, info.size)
                }
            }
        } finally {
            mirror?.release()
            try { codec.stop() } catch (_: IllegalStateException) { /* never started, or broken */ }
            codec.release()
            surface?.release()
        }
    }

    private fun format(width: Int, height: Int, bitRate: Int) =
        MediaFormat.createVideoFormat(MediaFormat.MIMETYPE_VIDEO_AVC, width, height).apply {
            setInteger(MediaFormat.KEY_COLOR_FORMAT, MediaCodecInfo.CodecCapabilities.COLOR_FormatSurface)
            setInteger(MediaFormat.KEY_BIT_RATE, bitRate)
            setInteger(MediaFormat.KEY_FRAME_RATE, 60) // required; the real rate follows the screen
            setFloat(MediaFormat.KEY_MAX_FPS_TO_ENCODER, 60f)
            setInteger(MediaFormat.KEY_I_FRAME_INTERVAL, 10)
            // A still screen gives no new frames: repeat the last, which also sharpens what was coded in a hurry.
            setLong(MediaFormat.KEY_REPEAT_PREVIOUS_FRAME_AFTER, 100_000)
            setInteger(MediaFormat.KEY_PRIORITY, 0)
            setInteger(MediaFormat.KEY_LATENCY, 1)
            setInteger(MediaFormat.KEY_MAX_B_FRAMES, 0)
            setInteger(MediaFormat.KEY_COLOR_STANDARD, MediaFormat.COLOR_STANDARD_BT709)
            setInteger(MediaFormat.KEY_COLOR_RANGE, MediaFormat.COLOR_RANGE_LIMITED)
            setInteger(MediaFormat.KEY_COLOR_TRANSFER, MediaFormat.COLOR_TRANSFER_SDR_VIDEO)
        }

    /** Hidden, and meant for the shell user: shows display 0 on [surface] as well. */
    private fun mirror(width: Int, height: Int, surface: Surface): VirtualDisplay {
        val int = Int::class.javaPrimitiveType
        return DisplayManager::class.java
            .getMethod("createVirtualDisplay", String::class.java, int, int, int, Surface::class.java)
            .invoke(null, "mbb-screen", width, height, 0, surface) as VirtualDisplay
    }

    private companion object {
        const val SOCKET_NAME = "mbb-screen"

        /** About 130 ms at 60 frames a second: enough for the network's round trip. */
        const val MAX_ON_THE_WAY = 8
        const val SCREEN_CHECK_NS = 100_000_000L
    }
}

/**
 * Dev tool: serves the picture without the mouse and keyboard.
 *   adb shell CLASSPATH=<apk> app_process / io.github.rel4xi0n.mbb.server.screen.ScreenProbe <seconds>
 */
object ScreenProbe {
    @JvmStatic
    fun main(args: Array<String>) {
        ScreenServer(io.github.rel4xi0n.mbb.server.DisplayManagerDisplaySize(null), ::println).start()
        Thread.sleep(args[0].toLong() * 1000)
    }
}
