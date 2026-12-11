package io.github.rel4xi0n.mbb.server

import android.graphics.PointF
import android.os.IBinder

/** Cursor position in display pixels. */
data class CursorPos(val x: Float, val y: Float)

/** Where Android's mouse cursor is right now, or null when that cannot be known. */
fun interface CursorLocator {
    fun position(): CursorPos?
}

/**
 * Reads the cursor position through the hidden IInputManager.getCursorPositionInLogicalDisplay(displayId)
 * (Android 15+; callable by the shell user, ~0.2 ms per call). Returns null where the API does not exist.
 */
class InputManagerCursorLocator(private val displayId: Int = 0) : CursorLocator {
    private val call: (() -> PointF?)? = try {
        val binder = Class.forName("android.os.ServiceManager")
            .getMethod("getService", String::class.java).invoke(null, "input") as IBinder
        val im = Class.forName("android.hardware.input.IInputManager\$Stub")
            .getMethod("asInterface", IBinder::class.java).invoke(null, binder)!!
        val method = im.javaClass.getMethod("getCursorPositionInLogicalDisplay", Int::class.javaPrimitiveType)
        val call: () -> PointF? = { method.invoke(im, displayId) as PointF? }
        call
    } catch (e: Exception) {
        println("[mbb] cursor position API unavailable: $e")
        null
    }

    override fun position(): CursorPos? = try {
        call?.invoke()?.let { CursorPos(it.x, it.y) }
    } catch (_: Exception) {
        null
    }
}
