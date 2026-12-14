package io.github.rel4xi0n.mbb.server

/** Display size in the cursor's coordinates (logical pixels, current rotation); [rotation] is Surface.ROTATION_*. */
data class Size(val width: Int, val height: Int, val rotation: Int = 0)

/** The current size of the default display, or null when it cannot be read. */
fun interface DisplaySize {
    fun current(): Size?
}

/**
 * Reads the live logical size of display 0 through the hidden `DisplayManagerGlobal` API, so a phone
 * turned to landscape after connecting is measured right. Falls back to [fallback] (from `wm size`).
 */
class DisplayManagerDisplaySize(private val fallback: Size?) : DisplaySize {
    private val read: (() -> Size?)? = try {
        val global = Class.forName("android.hardware.display.DisplayManagerGlobal")
        val instance = global.getMethod("getInstance").invoke(null)
        val getDisplayInfo = global.getMethod("getDisplayInfo", Int::class.javaPrimitiveType)
        val reader: () -> Size? = {
            getDisplayInfo.invoke(instance, 0)?.let { info ->
                val c = info.javaClass
                Size(c.getField("logicalWidth").getInt(info), c.getField("logicalHeight").getInt(info), c.getField("rotation").getInt(info))
            }
        }
        reader
    } catch (e: Throwable) {
        println("[mbb] display size API unavailable, using ${fallback}: $e")
        null
    }

    override fun current(): Size? = try {
        read?.invoke()
    } catch (e: Exception) {
        null
    } ?: fallback
}
