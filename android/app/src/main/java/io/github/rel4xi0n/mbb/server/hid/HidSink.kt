package io.github.rel4xi0n.mbb.server.hid

/** Something that accepts HID input reports: a UHID device on the phone, a fake in tests. */
interface HidSink {
    fun send(report: ByteArray)
    fun close()
}
