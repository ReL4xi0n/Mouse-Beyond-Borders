package io.github.rel4xi0n.mbb.server.clipboard

import io.github.rel4xi0n.mbb.server.protocol.ClipboardChunk
import io.github.rel4xi0n.mbb.server.protocol.Message
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class ClipboardSyncTest {
    private val sent = mutableListOf<Message>()
    private val written = mutableListOf<String>()
    private val sync = ClipboardSync(send = { sent += it }, write = { written += it })

    private fun chunks() = sent.filterIsInstance<ClipboardChunk>()

    @Test
    fun localTextIsSentAsOneChunk() {
        sync.onLocal("merhaba")
        assertEquals(listOf(ClipboardChunk(true, "merhaba".toByteArray())), sent)
    }

    @Test
    fun largeTextIsSplitAndReassembled() {
        val text = "ğ".repeat(150_000) // 2 bytes each in UTF-8: 300 000 bytes
        sync.onLocal(text)
        val chunks = chunks()
        assertEquals(5, chunks.size)
        assertTrue(chunks.all { it.data.size <= ClipboardSync.MAX_DATA })
        assertEquals(listOf(false, false, false, false, true), chunks.map { it.last })

        val received = mutableListOf<String>()
        val other = ClipboardSync(send = {}, write = { received += it })
        chunks.forEach(other::onRemote)
        assertEquals(listOf(text), received)
    }

    @Test
    fun remoteTextIsNotSentBack() {
        sync.onRemote(ClipboardChunk(true, "pc'den".toByteArray()))
        assertEquals(listOf("pc'den"), written)
        sync.onLocal("pc'den") // the phone's clipboard listener reports our own write
        assertEquals(emptyList<Message>(), sent)
    }

    @Test
    fun tooLargeIsSkipped() {
        sync.onLocal("a".repeat(ClipboardSync.MAX_BYTES + 1))
        assertEquals(emptyList<Message>(), sent)
    }

    @Test
    fun nonTextIsIgnored() {
        sync.onLocal(null)
        sync.onLocal("")
        assertEquals(emptyList<Message>(), sent)
    }

    @Test
    fun sameLocalTextTwiceIsSentOnce() {
        sync.onLocal("iki kez") // the A54 fires the listener twice per change
        sync.onLocal("iki kez")
        assertEquals(1, chunks().size)
    }

    @Test
    fun aChangedTextIsSentAgainAfterARemoteOne() {
        sync.onRemote(ClipboardChunk(true, "x".toByteArray()))
        sync.onLocal("y")
        sync.onLocal("x")
        assertEquals(listOf("y", "x"), chunks().map { String(it.data) })
    }

    @Test
    fun chunkSizeCanBeSmaller() {
        val small = ClipboardSync(send = { sent += it }, write = {}, chunkSize = 16_000)
        small.onLocal("a".repeat(40_000))
        assertEquals(listOf(16_000, 16_000, 8_000), chunks().map { it.data.size })
    }

    @Test
    fun sendingDoesNotBlockIncomingText() {
        // While a long text goes out, text from the PC must still get through (no shared lock held).
        val incoming = ClipboardChunk(true, "gelen".toByteArray())
        var finished = true
        lateinit var sync: ClipboardSync
        sync = ClipboardSync(send = {
            val other = Thread { sync.onRemote(incoming) }
            other.start()
            other.join(2000)
            finished = finished && !other.isAlive
        }, write = { written += it })
        sync.onLocal("giden")
        assertTrue(finished)
        assertEquals(listOf("gelen"), written)
    }
}
