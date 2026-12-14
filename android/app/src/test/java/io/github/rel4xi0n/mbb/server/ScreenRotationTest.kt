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
}
