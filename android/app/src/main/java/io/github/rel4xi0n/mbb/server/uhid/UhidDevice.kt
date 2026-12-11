package io.github.rel4xi0n.mbb.server.uhid

import android.system.Os
import android.system.OsConstants
import io.github.rel4xi0n.mbb.server.hid.HidSink
import java.io.FileDescriptor
import java.nio.ByteBuffer
import java.nio.ByteOrder

/**
 * A virtual HID device created through the kernel's /dev/uhid interface (see linux/uhid.h).
 * Android treats it exactly like a USB-attached device: real pointer, real keyboard layout.
 * Needs the shell user's rights, i.e. a process started by adb (app_process), not a normal app.
 */
class UhidDevice(name: String, descriptor: ByteArray, product: Int) : HidSink {
    private val fd: FileDescriptor = Os.open("/dev/uhid", OsConstants.O_RDWR, 0)
    private val buffer = ByteBuffer.allocate(EVENT_SIZE).order(ByteOrder.LITTLE_ENDIAN)

    init {
        require(descriptor.size <= DATA_MAX) { "descriptor too large" }
        write {
            putInt(UHID_CREATE2)
            putFixed(name, 128)
            putFixed("mbb", 64) // phys
            putFixed("", 64)    // uniq
            putShort(descriptor.size.toShort())
            putShort(BUS_USB.toShort())
            putInt(VENDOR_ID)
            putInt(product)
            putInt(0) // version
            putInt(0) // country
            put(descriptor)
        }
    }

    override fun send(report: ByteArray) {
        write {
            putInt(UHID_INPUT2)
            putShort(report.size.toShort())
            put(report)
        }
    }

    override fun close() {
        try {
            write { putInt(UHID_DESTROY) }
        } finally {
            Os.close(fd)
        }
    }

    @Synchronized
    private fun write(fill: ByteBuffer.() -> Unit) {
        buffer.clear()
        buffer.put(ByteArray(EVENT_SIZE)) // zero the whole event
        buffer.clear()
        buffer.fill()
        // The kernel reads min(count, sizeof(struct uhid_event)); always hand it the full struct.
        Os.write(fd, buffer.array(), 0, EVENT_SIZE)
    }

    private fun ByteBuffer.putFixed(text: String, size: Int) {
        val raw = text.toByteArray(Charsets.UTF_8)
        val field = ByteArray(size)
        raw.copyInto(field, 0, 0, minOf(raw.size, size - 1)) // keep a terminating NUL
        put(field)
    }

    private companion object {
        const val UHID_DESTROY = 1
        const val UHID_CREATE2 = 11
        const val UHID_INPUT2 = 12
        const val BUS_USB = 0x03
        const val DATA_MAX = 4096
        // u32 type + largest union member (uhid_create2_req: 128+64+64+2+2+4*4+4096), padded like the kernel's struct.
        const val EVENT_SIZE = 4380
        const val VENDOR_ID = 0x1209 // pid.codes open-source vendor id
    }
}
