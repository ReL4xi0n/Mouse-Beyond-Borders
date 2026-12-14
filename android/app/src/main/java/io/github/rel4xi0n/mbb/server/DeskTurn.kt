package io.github.rel4xi0n.mbb.server

import io.github.rel4xi0n.mbb.server.protocol.EdgeHit

/**
 * Converts between the desk (how the PC sees things: its mouse, which phone side faces the monitor, positions
 * along that side) and the phone's screen, when the picture on the screen is turned on the desk.
 *
 * That happens when the phone lies turned but its screen does not follow (rotation locked, or an app holds the
 * screen upright). The turn is [quarter]: how many quarter turns counterclockwise the screen's picture is turned
 * as seen on the desk. Edges are [EdgeHit] codes; positions along an edge are permille, left to right or top to
 * bottom, in their own frame.
 */
object DeskTurn {
    /**
     * [bodyTurn]: quarter turns counterclockwise the phone lies on the desk (1 = its top points left), as the
     * PC was told. [displayRotation]: Surface.ROTATION_* the screen has, which counts the same way, so a screen
     * that turned with the phone cancels the body turn out.
     */
    fun quarter(bodyTurn: Int, displayRotation: Int): Int = Math.floorMod(bodyTurn - displayRotation, 4)

    /** A desk movement in screen pixels. */
    fun toDisplay(q: Int, dx: Int, dy: Int): Pair<Int, Int> {
        var x = dx
        var y = dy
        // One quarter counterclockwise: desk right is screen down, desk up is screen right.
        repeat(Math.floorMod(q, 4)) { val nx = -y; y = x; x = nx }
        return x to y
    }

    fun toDesk(q: Int, dx: Int, dy: Int): Pair<Int, Int> = toDisplay(4 - Math.floorMod(q, 4), dx, dy)

    fun edgeToDisplay(q: Int, deskEdge: Int): Int = edgeOf(normal(deskEdge).let { (x, y) -> toDisplay(q, x, y) })

    fun edgeToDesk(q: Int, screenEdge: Int): Int = edgeOf(normal(screenEdge).let { (x, y) -> toDesk(q, x, y) })

    fun alongToDisplay(q: Int, deskEdge: Int, along: Int): Int {
        val runs = axis(deskEdge).let { (x, y) -> toDisplay(q, x, y) }
        return if (runs == axis(edgeToDisplay(q, deskEdge))) along else 1000 - along
    }

    fun alongToDesk(q: Int, screenEdge: Int, along: Int): Int {
        val runs = axis(screenEdge).let { (x, y) -> toDesk(q, x, y) }
        return if (runs == axis(edgeToDesk(q, screenEdge))) along else 1000 - along
    }

    /** The outward direction of an edge (y grows downward). */
    private fun normal(edge: Int): Pair<Int, Int> = when (edge) {
        EdgeHit.TOP -> 0 to -1
        EdgeHit.BOTTOM -> 0 to 1
        EdgeHit.LEFT -> -1 to 0
        else -> 1 to 0
    }

    private fun edgeOf(normal: Pair<Int, Int>): Int = when (normal) {
        0 to -1 -> EdgeHit.TOP
        0 to 1 -> EdgeHit.BOTTOM
        -1 to 0 -> EdgeHit.LEFT
        else -> EdgeHit.RIGHT
    }

    /** The direction "along" runs on an edge: left to right on top and bottom, top to bottom on the sides. */
    private fun axis(edge: Int): Pair<Int, Int> =
        if (edge == EdgeHit.TOP || edge == EdgeHit.BOTTOM) 1 to 0 else 0 to 1
}
