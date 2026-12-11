package io.github.rel4xi0n.mbb.spike

import android.graphics.PointF
import android.os.IBinder
import android.os.SystemClock

/** Throwaway: reads the mouse cursor position through hidden IInputManager APIs and times the call. */
object PointerSpike {
    @JvmStatic
    fun main(args: Array<String>) {
        val binder = Class.forName("android.os.ServiceManager")
            .getMethod("getService", String::class.java).invoke(null, "input") as IBinder
        val im = Class.forName("android.hardware.input.IInputManager\$Stub")
            .getMethod("asInterface", IBinder::class.java).invoke(null, binder)!!
        for (name in listOf("getCursorPositionInLogicalDisplay", "getCursorPositionInPhysicalDisplay")) {
            val m = im.javaClass.getMethod(name, Int::class.javaPrimitiveType)
            try {
                val t0 = SystemClock.elapsedRealtimeNanos()
                var p: PointF? = null
                repeat(100) { p = m.invoke(im, 0) as PointF? }
                val us = (SystemClock.elapsedRealtimeNanos() - t0) / 100 / 1000
                println("$name(0) = $p   (${us} us per call)")
            } catch (e: Exception) {
                println("$name(0) failed: ${e.cause ?: e}")
            }
        }
    }
}
