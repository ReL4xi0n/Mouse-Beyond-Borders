package io.github.rel4xi0n.mbb.server.screen

import io.github.rel4xi0n.mbb.server.Size
import java.io.DataOutputStream
import java.io.OutputStream
import kotlin.math.roundToInt

/**
 * The video's size for a screen: its longer side at most [maxSide], both sides whole 16-pixel blocks, which is what
 * H.264 codes; anything else would come out padded. The picture is stretched by less than one block.
 */
fun videoSize(screen: Size, maxSide: Int): Pair<Int, Int> {
    val scale = minOf(1.0, maxSide.toDouble() / maxOf(screen.width, screen.height))
    fun blocks(px: Int) = ((px * scale / 16).roundToInt() * 16).coerceAtLeast(16)
    return blocks(screen.width) to blocks(screen.height)
}

/**
 * Writes the picture's stream: u8 kind | u32 length | payload, big-endian.
 * [SIZE] (u16 width, u16 height) starts a new video; [DATA] is a piece of H.264 (Annex B), one frame or the
 * parameters before the first.
 */
class PacketWriter(out: OutputStream) {
    private val out = DataOutputStream(out)

    fun size(width: Int, height: Int) {
        out.writeByte(SIZE)
        out.writeInt(4)
        out.writeShort(width)
        out.writeShort(height)
        out.flush()
    }

    fun data(bytes: ByteArray, length: Int) {
        out.writeByte(DATA)
        out.writeInt(length)
        out.write(bytes, 0, length)
        out.flush()
    }

    companion object {
        const val SIZE = 1
        const val DATA = 2
    }
}

/**
 * How many frames may be on their way to the PC. Without a limit a slow network fills up with old pictures and the
 * screen lags by seconds; with it the encoder waits and skips what the screen showed meanwhile.
 */
class FrameWindow(private val max: Int) {
    private val lock = Object()
    private var onTheWay = 0

    @Volatile
    var closed = false
        private set

    fun sent() = synchronized(lock) { onTheWay++ }

    fun taken() = synchronized(lock) {
        onTheWay--
        lock.notifyAll()
    }

    fun close() = synchronized(lock) {
        closed = true
        lock.notifyAll()
    }

    /** Whether another frame may go; waits up to [ms] for it. */
    fun waitForRoom(ms: Long): Boolean = synchronized(lock) {
        val until = System.nanoTime() + ms * 1_000_000
        while (!closed && onTheWay >= max) {
            val left = (until - System.nanoTime()) / 1_000_000
            if (left <= 0) break
            lock.wait(left)
        }
        !closed && onTheWay < max
    }
}
