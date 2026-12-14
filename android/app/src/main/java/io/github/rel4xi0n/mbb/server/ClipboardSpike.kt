package io.github.rel4xi0n.mbb.server

import android.content.ClipData
import android.content.IOnPrimaryClipChangedListener
import android.os.IBinder
import android.os.Looper
import java.lang.reflect.Method

/**
 * Throwaway: is the clipboard usable as the shell user?
 *   adb shell CLASSPATH=<apk> app_process / io.github.rel4xi0n.mbb.server.ClipboardSpike list|get|set <text>|listen
 */
object ClipboardSpike {
    private const val PKG = "com.android.shell"

    @JvmStatic
    fun main(args: Array<String>) {
        val binder = Class.forName("android.os.ServiceManager")
            .getMethod("getService", String::class.java).invoke(null, "clipboard") as IBinder
        val clip = Class.forName("android.content.IClipboard\$Stub")
            .getMethod("asInterface", IBinder::class.java).invoke(null, binder)!!
        val methods = clip.javaClass.methods
        fun find(name: String) = methods.filter { it.name == name }.maxByOrNull { it.parameterCount }
            ?: error("no $name")

        when (args.getOrNull(0)) {
            "list" -> methods.filter { "PrimaryClip" in it.name }.forEach { println(it.toGenericString()) }
            "get" -> {
                val m = find("getPrimaryClip")
                println("using $m")
                val data = m.invoke(clip, *fill(m, null)) as ClipData?
                println("clip: ${data?.let { if (it.itemCount > 0) it.getItemAt(0).text else "(no items)" }}")
            }
            "set" -> {
                val m = find("setPrimaryClip")
                println("using $m")
                m.invoke(clip, *fill(m, ClipData.newPlainText("mbb", args.drop(1).joinToString(" "))))
                println("set ok")
            }
            "listen" -> {
                Looper.prepare()
                val m = find("addPrimaryClipChangedListener")
                println("using $m")
                val get = find("getPrimaryClip")
                val listener = object : IOnPrimaryClipChangedListener.Stub() {
                    override fun dispatchPrimaryClipChanged() {
                        val data = get.invoke(clip, *fill(get, null)) as ClipData?
                        println("changed: ${data?.takeIf { it.itemCount > 0 }?.getItemAt(0)?.text}")
                    }
                }
                m.invoke(clip, *fill(m, listener))
                println("listening")
                Looper.loop()
            }
            else -> println("usage: list|get|set <text>|listen")
        }
    }

    /** The first non-String object parameter gets [first]; the first String the package; other Strings null; ints 0. */
    private fun fill(m: Method, first: Any?): Array<Any?> {
        var packageGiven = false
        var firstGiven = false
        return m.parameterTypes.map { t ->
            when {
                t == String::class.java -> if (!packageGiven) { packageGiven = true; PKG } else null
                t == Int::class.javaPrimitiveType -> 0
                t == Boolean::class.javaPrimitiveType -> false
                !firstGiven -> { firstGiven = true; first }
                else -> null
            }
        }.toTypedArray()
    }
}
