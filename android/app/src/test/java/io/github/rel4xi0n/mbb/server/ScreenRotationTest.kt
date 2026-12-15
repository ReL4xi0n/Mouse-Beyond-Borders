package io.github.rel4xi0n.mbb.server

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder

class ScreenRotationTest {
    @get:Rule
    val tmp = TemporaryFolder()

    private val autoRotate = mapOf("accelerometer_rotation" to "1", "user_rotation" to "0")

    @Test
    fun aTurnedPhoneLocksItsScreenToThatTurn() {
        val values = autoRotate.toMutableMap()
        ScreenRotation(FakeSettingsShell(values), tmp.root.resolve("stash")).turnTo(3)
        assertEquals("0", values["accelerometer_rotation"])
        assertEquals("3", values["user_rotation"])
    }

    @Test
    fun turningBackUprightPutsTheUsersOwnRotationBack() {
        val values = autoRotate.toMutableMap()
        val rotation = ScreenRotation(FakeSettingsShell(values), tmp.root.resolve("stash"))
        rotation.turnTo(1)
        rotation.turnTo(2)
        rotation.turnTo(0)
        assertEquals(autoRotate, values)
        assertFalse(tmp.root.resolve("stash").exists())
    }

    @Test
    fun restoreAfterTurnsPutsTheOriginalsBack() {
        val values = autoRotate.toMutableMap()
        val rotation = ScreenRotation(FakeSettingsShell(values), tmp.root.resolve("stash"))
        rotation.turnTo(1)
        rotation.turnTo(3)
        rotation.restore()
        assertEquals(autoRotate, values)
    }

    @Test
    fun aServerKilledWhileTurnedStillRestoresTheTrueOriginals() {
        val values = autoRotate.toMutableMap()
        val stash = tmp.root.resolve("stash")
        ScreenRotation(FakeSettingsShell(values), stash).turnTo(1) // killed here
        ScreenRotation(FakeSettingsShell(values), stash).restore()
        assertEquals(autoRotate, values)
    }

    @Test
    fun uprightWithNothingTurnedTouchesNothing() {
        val shell = FakeSettingsShell(autoRotate.toMutableMap())
        ScreenRotation(shell, tmp.root.resolve("stash")).turnTo(0)
        assertEquals(emptyList<List<String>>(), shell.calls)
    }

    // --- Android moves a locked rotation to upright by itself when an upright-only app turns the screen back ---

    private val values = autoRotate.toMutableMap()
    private var screen = 0

    private fun keeper(turn: Int): RotationKeeper {
        val rotation = ScreenRotation(FakeSettingsShell(values), tmp.root.resolve("stash"))
        rotation.turnTo(turn)
        screen = turn
        return RotationKeeper({ Size(1080, 2340, screen) }, rotation).also { it.step(0) }
    }

    /** An upright-only app opens: the screen turns back, and a moment later Android rewrites the lock. */
    private fun uprightAppOpens(keeper: RotationKeeper, at: Long) {
        screen = 0
        keeper.step(at)
        values["user_rotation"] = "0"
    }

    @Test
    fun theTurnIsPutBackAfterAnUprightAppMadeAndroidDropIt() {
        val keeper = keeper(3)
        uprightAppOpens(keeper, 1000)
        keeper.step(1000 + RotationKeeper.CHECKS_MS.last())
        assertEquals("3", values["user_rotation"])
    }

    @Test
    fun theUsersOwnAutoRotateIsRespected() {
        val keeper = keeper(3)
        uprightAppOpens(keeper, 1000)
        values["accelerometer_rotation"] = "1"
        keeper.step(1000 + RotationKeeper.CHECKS_MS.last())
        assertEquals("0", values["user_rotation"])
    }

    @Test
    fun anUprightPhoneIsLeftAlone() {
        val keeper = keeper(0)
        screen = 1
        keeper.step(1000)
        values["user_rotation"] = "1"
        keeper.step(10_000)
        assertEquals("1", values["user_rotation"])
    }

    @Test
    fun aLockLostWithoutTheScreenTurningComesBackToo() {
        val keeper = keeper(3)
        screen = 0
        keeper.step(1000)
        keeper.step(4000) // the checks after the turn are over
        values["user_rotation"] = "0"
        keeper.step(5000)
        keeper.step(4000 + RotationKeeper.SLOW_MS)
        assertEquals("3", values["user_rotation"])
    }

    @Test
    fun settingsAreOnlyReadAfterTheScreenTurned() {
        val shell = FakeSettingsShell(values)
        val rotation = ScreenRotation(shell, tmp.root.resolve("stash")).also { it.turnTo(3) }
        screen = 3
        val keeper = RotationKeeper({ Size(1080, 2340, screen) }, rotation).also { it.step(0) }
        val before = shell.calls.size
        (1L..100L).forEach { keeper.step(it * 250) }
        assertEquals(before, shell.calls.size)
    }
}
