package io.github.rel4xi0n.mbb.server

import io.github.rel4xi0n.mbb.server.protocol.EdgeHit.Companion.BOTTOM
import io.github.rel4xi0n.mbb.server.protocol.EdgeHit.Companion.LEFT
import io.github.rel4xi0n.mbb.server.protocol.EdgeHit.Companion.RIGHT
import io.github.rel4xi0n.mbb.server.protocol.EdgeHit.Companion.TOP
import org.junit.Assert.assertEquals
import org.junit.Test

/**
 * The running example: a phone lying on the desk turned a quarter counterclockwise (its top points left), its
 * screen locked upright, so the picture is turned too (quarter 1).
 */
class DeskTurnTest {
    @Test
    fun quarterIsTheBodyTurnTheScreenDidNotFollow() {
        assertEquals(1, DeskTurn.quarter(bodyTurn = 1, displayRotation = 0)) // rotation locked
        assertEquals(0, DeskTurn.quarter(bodyTurn = 1, displayRotation = 1)) // auto-rotate followed the phone
        assertEquals(3, DeskTurn.quarter(bodyTurn = 0, displayRotation = 1))
    }

    @Test
    fun uprightChangesNothing() {
        assertEquals(7 to -3, DeskTurn.toDisplay(0, 7, -3))
        assertEquals(TOP, DeskTurn.edgeToDisplay(0, TOP))
        assertEquals(250, DeskTurn.alongToDisplay(0, TOP, 250))
    }

    @Test
    fun mouseRightOnTheDeskIsDownTheTurnedScreen() {
        // The phone's bottom points right, so screen-down is desk-right; its right side points up.
        assertEquals(0 to 5, DeskTurn.toDisplay(1, 5, 0))
        assertEquals(5 to 0, DeskTurn.toDisplay(1, 0, -5))
    }

    @Test
    fun theSideFacingTheMonitorAboveIsTheScreensRightEdge() {
        assertEquals(RIGHT, DeskTurn.edgeToDisplay(1, TOP))
        assertEquals(TOP, DeskTurn.edgeToDesk(1, RIGHT))
        assertEquals(TOP, DeskTurn.edgeToDisplay(1, LEFT)) // the top points left
    }

    @Test
    fun alongFollowsTheDeskLeftToRight() {
        // Desk left-to-right along the top-facing side runs down the screen's right edge: same direction.
        assertEquals(200, DeskTurn.alongToDisplay(1, TOP, 200))
        // Desk top-to-bottom along the left-facing side runs right-to-left across the screen's top: reversed.
        assertEquals(800, DeskTurn.alongToDisplay(1, LEFT, 200))
        assertEquals(200, DeskTurn.alongToDesk(1, TOP, 800))
    }

    @Test
    fun upsideDownMirrorsEverything() {
        assertEquals(-5 to 3, DeskTurn.toDisplay(2, 5, -3))
        assertEquals(BOTTOM, DeskTurn.edgeToDisplay(2, TOP))
        assertEquals(700, DeskTurn.alongToDisplay(2, TOP, 300))
    }

    @Test
    fun everyConversionRoundTrips() {
        for (q in 0..3) for (edge in listOf(TOP, BOTTOM, LEFT, RIGHT)) {
            val shown = DeskTurn.edgeToDisplay(q, edge)
            assertEquals(edge, DeskTurn.edgeToDesk(q, shown))
            assertEquals(123, DeskTurn.alongToDesk(q, shown, DeskTurn.alongToDisplay(q, edge, 123)))
        }
    }
}
