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

/** What the ruler shows on a phone lying [turn] (see SetPhoneTurn); [pointer]: the PC's mouse is on the phone. */
data class RulerView(val ruler: ShowRuler, val gate: Gate, val turn: Int, val pointer: Boolean)

/**
 * The phone's own ruler along the edge facing the monitor: its centimetres counted from its middle, the gate the
 * cursor comes and goes through, and a line through the gate's middle. Drawn on a bare screen layer above everything,
 * which the shell user may create: it takes no touches and no focus, and apps do not notice it. It goes away with
 * this process.
 *
 * The layer also covers Android's mouse cursor, so over the ruler the cursor is drawn here.
 */
class PhoneRuler(
    private val display: DisplaySize,
    private val cursor: CursorLocator,
    private val log: (String) -> Unit,
) : AutoCloseable {
    /** A view with the cursor's place on the ruler, or null while it is elsewhere. */
    private data class Picture(val view: RulerView, val cursor: CursorPos?)

    private val lock = Object()
    private var wanted: RulerView? = null
    private var closed = false

    private val thread = Thread(::run, "mbb-ruler").apply { isDaemon = true; start() }

    /** Shows the ruler, or hides it. Returns at once; only the latest is drawn. */
    fun show(view: RulerView?) = synchronized(lock) {
        wanted = view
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
        var drawn: Picture? = null
        try {
            while (true) {
                val next = synchronized(lock) {
                    // While shown, look now and then whether the screen turned, and often where the cursor is.
                    if (!closed && wanted == drawn?.view)
                        lock.wait(if (drawn == null) 0 else if (wanted!!.pointer) FRAME_MS else SCREEN_CHECK_MS)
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
                val picture = Picture(next, if (next.pointer) cursorOn(next.ruler, size, quarter(next, size)) else null)
                if (picture == drawn && layer?.size == size) continue
                if (layer?.size != size) {
                    layer?.close()
                    layer = Layer(size)
                }
                layer!!.draw { draw(it, size, picture) }
                drawn = picture
            }
        } catch (e: Throwable) {
            log("ruler unavailable: $e") // everything else goes on without it
        } finally {
            layer?.close()
        }
    }

    private fun quarter(view: RulerView, size: Size) = DeskTurn.quarter(view.turn, size.rotation)

    private fun cursorOn(ruler: ShowRuler, size: Size, q: Int): CursorPos? {
        val at = cursor.position() ?: return null
        val edge = DeskTurn.edgeToDisplay(q, ruler.edge)
        val (inward, edgePx) = when (edge) {
            EdgeHit.TOP -> at.y to size.width
            EdgeHit.BOTTOM -> size.height - 1 - at.y to size.width
            EdgeHit.LEFT -> at.x to size.height
            else -> size.width - 1 - at.x to size.height
        }
        return at.takeIf { inward <= STRIP_MM * edgePx / (ruler.lengthTenthMm / 10f) }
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
    private fun number(canvas: Canvas, n: Int, x: Float, y: Float, height: Float, colour: Int) {
        pen.color = colour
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

    private fun draw(canvas: Canvas, size: Size, picture: Picture) {
        val (ruler, gate) = picture.view
        val q = quarter(picture.view, size)
        canvas.save()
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
        val lengthMm = ruler.lengthTenthMm / 10f
        val mm = length / lengthMm // pixels in one
        val from = (gate.from / 1000 * length).toFloat()
        val to = (gate.to / 1000 * length).toFloat()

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

        fun block(a0: Float, a1: Float, i1: Float, colour: Int) {
            fill.color = colour
            canvas.drawRect(
                minOf(x(a0, 0f), x(a1, i1)), minOf(y(a0, 0f), y(a1, i1)),
                maxOf(x(a0, 0f), x(a1, i1)), maxOf(y(a0, 0f), y(a1, i1)), fill,
            )
        }

        val middle = (from + to) / 2
        line(middle, 0f, middle, across, 0.9f * mm, Color.BLACK)
        line(middle, 0f, middle, across, 0.4f * mm, SKY)

        val depth = STRIP_MM * mm
        block(0f, length, depth, SHADE)
        block(from, to, depth, SKY)
        // The ends to drag, in the colours of the monitor's: green leads to green, pink to pink.
        val grip = minOf(2f * mm, (to - from) / 3)
        block(from, from + grip, depth, GREEN)
        block(to - grip, to, depth, PINK)
        for (tick in rulerTicks(-lengthMm / 2, lengthMm / 2, length)) {
            val colour = if (tick.at in from..to) NAVY else LIGHT
            if (tick.cm == 0) line(tick.at, 0f, tick.at, depth, 0.7f * mm, ORANGE)
            else line(tick.at, 0f, tick.at, (if (tick.cm == null) 2f else 4f) * mm, 0.3f * mm, colour)
            if (tick.cm == null || tick.cm == 0) continue
            val room = 2.2f * mm // clear of the grips and the corners
            if (minOf(abs(tick.at - from), abs(tick.at - to)) < room + grip || tick.at < room || tick.at > length - room) continue
            val inward = 7.2f * mm
            number(canvas, tick.cm, x(tick.at, inward), y(tick.at, inward), 2.7f * mm, colour)
        }
        if (ruler.marker != ShowRuler.NO_MARKER) {
            // Where the PC's pointer would come out right now.
            val at = ruler.marker.coerceIn(0, 1000) / 1000f * length
            line(at, 0f, at, depth * 1.4f, 1.4f * mm, NAVY)
            line(at, 0f, at, depth * 1.4f, 0.8f * mm, Color.WHITE)
        }

        // The gate's middle, with an arrow onto the monitor.
        fill.color = NAVY
        canvas.drawPath(Path().apply {
            moveTo(x(middle, 0f), y(middle, 0f))
            lineTo(x(middle - 2f * mm, 3.2f * mm), y(middle - 2f * mm, 3.2f * mm))
            lineTo(x(middle + 2f * mm, 3.2f * mm), y(middle + 2f * mm, 3.2f * mm))
            close()
        }, fill)
        canvas.restore()
        picture.cursor?.let { arrow(canvas, it, mm) }
    }

    /** A mouse cursor, upright on the screen like Android's own, which is below this layer. */
    private fun arrow(canvas: Canvas, at: CursorPos, mm: Float) {
        val shape = Path().apply {
            moveTo(0f, 0f)
            for ((x, y) in ARROW) lineTo(x * 0.28f * mm, y * 0.28f * mm)
            close()
            offset(at.x, at.y)
        }
        fill.color = Color.BLACK
        canvas.drawPath(shape, fill)
        line.color = Color.WHITE
        line.strokeWidth = 0.3f * mm
        line.style = Paint.Style.STROKE
        canvas.drawPath(shape, line)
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

    companion object {
        /** How far the ruler reaches into the screen. */
        const val STRIP_MM = 10f

        private const val SCREEN_CHECK_MS = 200L
        private const val FRAME_MS = 16L
        private val ARROW = listOf(0f to 14f, 3.2f to 11f, 5.4f to 16f, 7.6f to 15f, 5.4f to 10.2f, 10f to 10.2f)
        private val SHADE = 0xE6181C26.toInt()
        private val LIGHT = 0xFFF4F7FB.toInt()
        private val GREEN = 0xFF1FD68A.toInt()
        private val PINK = 0xFFFF4FA0.toInt()
        private const val LAYER = Int.MAX_VALUE - 10
        private val SKY = 0xFF4CC2FF.toInt()
        private val NAVY = 0xFF101A33.toInt()
        private val ORANGE = 0xFFFF7A00.toInt()

        private const val DIGIT_W = 4f
        private const val DIGIT_H = 6f
        private const val DIGIT_STEP = 5.4f
        private val DIGITS: List<Path> by lazy {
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
        val n = args.map { it.toInt() } // edge, turn, length, marker (-1 = none), from, to, seconds[, cursor x, y]
        val at = if (n.size > 8) CursorPos(n[7].toFloat(), n[8].toFloat()) else null
        PhoneRuler(DisplayManagerDisplaySize(null), { at }, ::println).use {
            val marker = if (n[3] < 0) ShowRuler.NO_MARKER else n[3]
            it.show(RulerView(ShowRuler(n[0], n[2], marker), Gate(n[4].toDouble(), n[5].toDouble()), n[1], at != null))
            Thread.sleep(n[6] * 1000L)
        }
    }
}
