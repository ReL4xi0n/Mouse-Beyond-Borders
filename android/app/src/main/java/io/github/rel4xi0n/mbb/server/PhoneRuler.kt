package io.github.rel4xi0n.mbb.server

import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.graphics.Path
import android.graphics.PixelFormat
import android.graphics.PorterDuff
import android.view.Surface
import android.view.SurfaceControl
import io.github.rel4xi0n.mbb.server.protocol.EdgeHit
import io.github.rel4xi0n.mbb.server.protocol.ShowRuler
import kotlin.math.abs
import kotlin.math.ceil
import kotlin.math.floor

/** A mark every 5 mm, [at] pixels along the edge; whole centimetres carry their number. */
data class RulerTick(val at: Float, val cm: Int?)

/** The marks of a scale that counts from 0, on an edge that runs from [startMm] to [endMm] on it. */
fun rulerTicks(startMm: Float, endMm: Float, lengthPx: Float): List<RulerTick> {
    if (endMm <= startMm) return emptyList()
    return (ceil(startMm / 5).toInt()..floor(endMm / 5).toInt()).map { half ->
        RulerTick((half * 5 - startMm) / (endMm - startMm) * lengthPx, if (half % 2 == 0) abs(half / 2) else null)
    }
}

/**
 * The phone's half of the ruler: the monitor's centimetre scale carried on along the edge facing the monitor, and a
 * line through the phone's middle. Drawn on a bare screen layer above everything, which the shell user may create:
 * it takes no touches and no focus, and apps do not notice it. It goes away with this process.
 */
class PhoneRuler(private val display: DisplaySize, private val log: (String) -> Unit) : AutoCloseable {
    private val lock = Object()
    private var wanted: Pair<ShowRuler, Int>? = null
    private var closed = false

    private val thread = Thread(::run, "mbb-ruler").apply { isDaemon = true; start() }

    /** Shows [ruler] for a phone lying [turn] (see SetPhoneTurn), or hides it. Returns at once; only the latest is drawn. */
    fun show(ruler: ShowRuler?, turn: Int) = synchronized(lock) {
        wanted = ruler?.let { it to turn }
        lock.notifyAll()
    }

    override fun close() {
        synchronized(lock) {
            closed = true
            lock.notifyAll()
        }
        thread.join(1000)
    }

    private fun run() {
        var layer: Layer? = null
        var drawn: Pair<ShowRuler, Int>? = null
        try {
            while (true) {
                val next = synchronized(lock) {
                    // While shown, look now and then whether the screen turned.
                    if (!closed && wanted == drawn) lock.wait(if (drawn == null) 0 else SCREEN_CHECK_MS)
                    if (closed) return
                    wanted
                }
                val size = next?.let { display.current() }
                if (next == null || size == null) {
                    layer?.close()
                    layer = null
                    drawn = null
                    if (next != null) Thread.sleep(SCREEN_CHECK_MS)
                    continue
                }
                if (next == drawn && layer?.size == size) continue
                if (layer?.size != size) {
                    layer?.close()
                    layer = Layer(size)
                }
                layer!!.draw { draw(it, size, next.first, DeskTurn.quarter(next.second, size.rotation)) }
                drawn = next
            }
        } catch (e: Throwable) {
            log("ruler unavailable: $e") // everything else goes on without it
        } finally {
            layer?.close()
        }
    }

    private val line = Paint(Paint.ANTI_ALIAS_FLAG)
    private val fill = Paint(Paint.ANTI_ALIAS_FLAG)
    private val pen = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = NAVY
        style = Paint.Style.STROKE
        strokeCap = Paint.Cap.ROUND
        strokeJoin = Paint.Join.ROUND
        strokeWidth = 0.85f // in the digits' own units
    }

    /**
     * Draws a number around (x, y). Text is not an option: started without an app this process has no fonts, and
     * touching one aborts it.
     */
    private fun number(canvas: Canvas, n: Int, x: Float, y: Float, height: Float) {
        val digits = n.toString()
        canvas.save()
        canvas.translate(x, y)
        canvas.scale(height / DIGIT_H, height / DIGIT_H)
        canvas.translate(-(digits.length * DIGIT_STEP - (DIGIT_STEP - DIGIT_W)) / 2, -DIGIT_H / 2)
        for (c in digits) {
            canvas.drawPath(DIGITS[c - '0'], pen)
            canvas.translate(DIGIT_STEP, 0f)
        }
        canvas.restore()
    }

    private fun draw(canvas: Canvas, size: Size, ruler: ShowRuler, q: Int) {
        // Everything below is in desk terms, so the numbers stand upright for the person at the desk.
        val (w, h) = size.width.toFloat() to size.height.toFloat()
        when (q) {
            1 -> canvas.translate(w, 0f)
            2 -> canvas.translate(w, h)
            3 -> canvas.translate(0f, h)
        }
        canvas.rotate(90f * q)
        val (width, height) = if (q % 2 == 1) h to w else w to h

        val horizontal = ruler.edge == EdgeHit.TOP || ruler.edge == EdgeHit.BOTTOM
        val length = if (horizontal) width else height
        val across = if (horizontal) height else width
        val (start, end) = ruler.start / 10f to ruler.end / 10f
        if (end <= start) return
        val mm = length / (end - start)

        fun x(along: Float, inward: Float) = when (ruler.edge) {
            EdgeHit.LEFT -> inward
            EdgeHit.RIGHT -> width - inward
            else -> along
        }
        fun y(along: Float, inward: Float) = when (ruler.edge) {
            EdgeHit.TOP -> inward
            EdgeHit.BOTTOM -> height - inward
            else -> along
        }
        fun line(a0: Float, i0: Float, a1: Float, i1: Float, thick: Float, colour: Int) {
            line.color = colour
            line.strokeWidth = thick
            canvas.drawLine(x(a0, i0), y(a0, i0), x(a1, i1), y(a1, i1), line)
        }

        val middle = length / 2
        line(middle, 0f, middle, across, 0.9f * mm, Color.BLACK)
        line(middle, 0f, middle, across, 0.4f * mm, SKY)

        val depth = STRIP_MM * mm
        fill.color = SKY
        canvas.drawRect(
            minOf(x(0f, 0f), x(length, depth)), minOf(y(0f, 0f), y(length, depth)),
            maxOf(x(0f, 0f), x(length, depth)), maxOf(y(0f, 0f), y(length, depth)), fill,
        )
        for (tick in rulerTicks(start, end, length)) {
            if (tick.cm == 0) line(tick.at, 0f, tick.at, depth, 0.7f * mm, ORANGE)
            else line(tick.at, 0f, tick.at, (if (tick.cm == null) 2f else 4f) * mm, 0.3f * mm, NAVY)
            if (tick.cm == null || tick.cm == 0) continue
            val inward = 7.2f * mm
            number(canvas, tick.cm, x(tick.at, inward), y(tick.at, inward), 2.7f * mm)
        }

        // The middle, with an arrow onto the monitor: it meets the monitor's arrow tip to tip.
        fill.color = NAVY
        canvas.drawPath(Path().apply {
            moveTo(x(middle, 0f), y(middle, 0f))
            lineTo(x(middle - 2f * mm, 3.2f * mm), y(middle - 2f * mm, 3.2f * mm))
            lineTo(x(middle + 2f * mm, 3.2f * mm), y(middle + 2f * mm, 3.2f * mm))
            close()
        }, fill)
    }

    /** A transparent layer over the whole screen. */
    private class Layer(val size: Size) : AutoCloseable {
        private val control = SurfaceControl.Builder().setName("mbb-ruler").setBufferSize(size.width, size.height)
            .setFormat(PixelFormat.TRANSLUCENT).build()
        private val surface = Surface(control)

        init {
            SurfaceControl.Transaction().use { t ->
                // Hidden: puts a layer without a parent on the built-in display.
                t.javaClass.getMethod("setLayerStack", SurfaceControl::class.java, Int::class.javaPrimitiveType)
                    .invoke(t, control, 0)
                t.setLayer(control, LAYER).setVisibility(control, true).apply()
            }
        }

        fun draw(block: (Canvas) -> Unit) {
            val canvas = surface.lockCanvas(null)
            try {
                canvas.drawColor(Color.TRANSPARENT, PorterDuff.Mode.CLEAR)
                block(canvas)
            } finally {
                surface.unlockCanvasAndPost(canvas)
            }
        }

        override fun close() {
            SurfaceControl.Transaction().use { it.reparent(control, null).apply() }
            surface.release()
            control.release()
        }
    }

    private companion object {
        const val SCREEN_CHECK_MS = 200L
        const val STRIP_MM = 10f
        const val LAYER = Int.MAX_VALUE - 10
        val SKY = 0xFF4CC2FF.toInt()
        val NAVY = 0xFF101A33.toInt()
        val ORANGE = 0xFFFF7A00.toInt()

        const val DIGIT_W = 4f
        const val DIGIT_H = 6f
        const val DIGIT_STEP = 5.4f
        val DIGITS: List<Path> by lazy {
            fun path(draw: Path.() -> Unit) = Path().apply(draw)
            listOf(
                path { addOval(0f, 0f, 4f, 6f, Path.Direction.CW) },
                path { moveTo(0.9f, 1.3f); lineTo(2.5f, 0f); lineTo(2.5f, 6f) },
                path { addArc(0f, 0f, 4f, 3.6f, 180f, 200f); lineTo(0f, 6f); lineTo(4f, 6f) },
                path { addArc(0.3f, 0f, 3.7f, 2.9f, 200f, 250f); arcTo(0f, 2.9f, 4f, 6f, 270f, 245f, false) },
                path { moveTo(3f, 6f); lineTo(3f, 0f); lineTo(0f, 4.2f); lineTo(4f, 4.2f) },
                path { moveTo(3.6f, 0f); lineTo(0.7f, 0f); lineTo(0.45f, 2.75f); arcTo(0f, 2.1f, 4f, 6f, 221f, 290f, false) },
                path { addOval(0f, 2.3f, 4f, 6f, Path.Direction.CW); moveTo(3.2f, 0f); quadTo(0.1f, 1.2f, 0f, 4.1f) },
                path { moveTo(0f, 0f); lineTo(4f, 0f); lineTo(1.4f, 6f) },
                path {
                    addOval(0.4f, 0f, 3.6f, 2.8f, Path.Direction.CW)
                    addOval(0f, 2.8f, 4f, 6f, Path.Direction.CW)
                },
                path { addOval(0f, 0f, 4f, 3.7f, Path.Direction.CW); moveTo(4f, 1.9f); quadTo(3.9f, 4.8f, 0.8f, 6f) },
            )
        }
    }
}

/**
 * Dev tool: shows the ruler for a few seconds, without the PC app.
 *   adb shell CLASSPATH=<apk> app_process / io.github.rel4xi0n.mbb.server.RulerProbe <edge 0-3> <turn 0-3> <start> <end> <seconds>
 */
object RulerProbe {
    @JvmStatic
    fun main(args: Array<String>) {
        val (edge, turn, start, end, seconds) = args.map { it.toInt() }
        PhoneRuler(DisplayManagerDisplaySize(null), ::println).use {
            // A sixth argument drags it there from that many tenths of a millimetre away, as fast as a mouse reports.
            val away = args.getOrNull(5)?.toInt() ?: 0
            for (left in away downTo 1) {
                it.show(ShowRuler(edge, start - left, end - left), turn)
                Thread.sleep(8)
            }
            it.show(ShowRuler(edge, start, end), turn)
            Thread.sleep(seconds * 1000L)
        }
    }
}
