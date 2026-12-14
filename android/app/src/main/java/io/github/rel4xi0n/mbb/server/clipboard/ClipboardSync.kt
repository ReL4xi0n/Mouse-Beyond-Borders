package io.github.rel4xi0n.mbb.server.clipboard

import io.github.rel4xi0n.mbb.server.protocol.ClipboardChunk
import io.github.rel4xi0n.mbb.server.protocol.Message
import java.io.ByteArrayOutputStream

/**
 * Keeps the phone's and the PC's clipboards equal for text. Text goes over the link as UTF-8 in
 * [ClipboardChunk]s; the last one carries `last`. The text last synced either way is remembered, so a
 * clipboard listener reporting our own write (or the same change twice) sends nothing back.
 * Called from the clipboard listener's thread and the link's thread.
 */
class ClipboardSync(
    private val send: (Message) -> Unit,
    private val write: (String) -> Unit,
    private val chunkSize: Int = MAX_DATA,
) {
    private var lastSynced: String? = null
    private val incoming = ByteArrayOutputStream()
    private var incomingTooLarge = false

    /** The phone's clipboard changed to [text] (null: not text). */
    fun onLocal(text: String?) {
        val chunks = synchronized(this) {
            if (text.isNullOrEmpty() || text == lastSynced) return
            val bytes = text.toByteArray(Charsets.UTF_8)
            if (bytes.size > MAX_BYTES) return
            lastSynced = text
            val size = chunkSize.coerceIn(1, MAX_DATA)
            (bytes.indices step size).map { at ->
                val end = minOf(at + size, bytes.size)
                ClipboardChunk(end == bytes.size, bytes.copyOfRange(at, end))
            }
        }
        // Outside the lock: sending may wait on the link, and text from the PC must not wait for it.
        chunks.forEach(send)
    }

    /** A piece of the PC's clipboard; the text is written to the phone when the last piece arrives. */
    @Synchronized
    fun onRemote(chunk: ClipboardChunk) {
        if (incoming.size() + chunk.data.size > MAX_BYTES) incomingTooLarge = true
        if (!incomingTooLarge) incoming.write(chunk.data)
        if (!chunk.last) return
        val text = if (incomingTooLarge) null else incoming.toString(Charsets.UTF_8.name())
        incoming.reset()
        incomingTooLarge = false
        if (text.isNullOrEmpty()) return
        lastSynced = text
        write(text)
    }

    companion object {
        /** Larger texts are not synced: 1 MiB of UTF-8. */
        const val MAX_BYTES = 1_048_576
        const val MAX_DATA = ClipboardChunk.MAX_DATA
    }
}
