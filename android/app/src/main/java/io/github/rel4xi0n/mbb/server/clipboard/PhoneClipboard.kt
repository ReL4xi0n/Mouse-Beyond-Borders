package io.github.rel4xi0n.mbb.server.clipboard

import android.content.ClipData
import android.content.IOnPrimaryClipChangedListener
import android.os.IBinder
import java.lang.reflect.Method
import java.util.concurrent.Executors
import java.util.concurrent.ScheduledExecutorService
import java.util.concurrent.TimeUnit

/** The phone's clipboard, as text. */
interface PhoneClipboard {
    /** The current text, or null when it is empty, not text, or unreadable. */
    fun read(): String?
    fun write(text: String)
    /** Calls [onChange] (on another thread) whenever the clipboard may have changed. */
    fun listen(onChange: () -> Unit)
}

/**
 * The system clipboard through the hidden IClipboard service, as the shell user (docs/spikes/2026-12-14-clipboard.md).
 * Overloads differ between Android versions, so each method is picked by name and its parameters filled by type:
 * the first String is the package, other Strings (attribution tag) null, ints (user id, device id) 0.
 */
class ShellClipboard(private val log: (String) -> Unit) : PhoneClipboard, AutoCloseable {
    private val service: Any? = try {
        val binder = Class.forName("android.os.ServiceManager")
            .getMethod("getService", String::class.java).invoke(null, "clipboard") as IBinder
        Class.forName("android.content.IClipboard\$Stub").getMethod("asInterface", IBinder::class.java).invoke(null, binder)
    } catch (e: Exception) {
        log("clipboard unavailable: $e")
        null
    }

    private fun method(name: String): Method? =
        service?.javaClass?.methods?.filter { it.name == name }?.maxByOrNull { it.parameterCount }

    private val get = method("getPrimaryClip")
    private val set = method("setPrimaryClip")
    private val add = method("addPrimaryClipChangedListener")
    private val remove = method("removePrimaryClipChangedListener")

    private var listener: IOnPrimaryClipChangedListener.Stub? = null
    private var poller: ScheduledExecutorService? = null

    override fun read(): String? = try {
        val clip = get?.invoke(service, *args(get, null)) as ClipData?
        // Password managers mark copies as sensitive: those stay on the phone.
        val sensitive = clip?.description?.extras?.getBoolean(EXTRA_IS_SENSITIVE) == true
        if (sensitive) null else clip?.takeIf { it.itemCount > 0 }?.getItemAt(0)?.text?.toString()
    } catch (e: Exception) {
        log("clipboard read failed: ${e.cause ?: e}")
        null
    }

    override fun write(text: String) {
        try {
            set?.invoke(service, *args(set, ClipData.newPlainText("Mouse Beyond Borders", text)))
        } catch (e: Exception) {
            log("clipboard write failed: ${e.cause ?: e}")
        }
    }

    override fun listen(onChange: () -> Unit) {
        if (service == null) return // already logged; polling could not read anything either
        val l = object : IOnPrimaryClipChangedListener.Stub() {
            override fun dispatchPrimaryClipChanged() = onChange()
        }
        try {
            add!!.invoke(service, *args(add, l))
            listener = l
        } catch (e: Exception) {
            log("clipboard listener unavailable (${e.cause ?: e}); polling every ${POLL_MS} ms")
            poller = Executors.newSingleThreadScheduledExecutor { r -> Thread(r, "mbb-clipboard").apply { isDaemon = true } }
                .also { it.scheduleWithFixedDelay(onChange, POLL_MS, POLL_MS, TimeUnit.MILLISECONDS) }
        }
    }

    override fun close() {
        listener?.let { l -> try { remove?.invoke(service, *args(remove, l)) } catch (_: Exception) { } }
        listener = null
        poller?.shutdownNow()
        poller = null
    }

    private fun args(m: Method, first: Any?): Array<Any?> {
        var packageGiven = false
        var firstGiven = false
        return m.parameterTypes.map { t ->
            when {
                t == String::class.java -> if (!packageGiven) { packageGiven = true; PACKAGE } else null
                t == Int::class.javaPrimitiveType -> 0
                t == Boolean::class.javaPrimitiveType -> false
                !firstGiven -> { firstGiven = true; first }
                else -> null
            }
        }.toTypedArray()
    }

    private companion object {
        const val PACKAGE = "com.android.shell"
        /** ClipDescription.EXTRA_IS_SENSITIVE (API 33); apps on older versions may set it too. */
        const val EXTRA_IS_SENSITIVE = "android.content.extra.IS_SENSITIVE"
        const val POLL_MS = 500L
    }
}
