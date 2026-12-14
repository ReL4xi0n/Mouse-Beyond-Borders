package io.github.rel4xi0n.mbb.server

/**
 * Dev tool: prints the mouse cursor's position on the default display, e.g. to check pointer speed.
 *   adb shell CLASSPATH=<apk> app_process / io.github.rel4xi0n.mbb.server.CursorProbe
 */
object CursorProbe {
    @JvmStatic
    fun main(args: Array<String>) {
        val at = InputManagerCursorLocator().position()
        println(if (at == null) "cursor unknown" else "cursor ${at.x} ${at.y}")
        println("display ${DisplayManagerDisplaySize(null).current()}")
    }
}
