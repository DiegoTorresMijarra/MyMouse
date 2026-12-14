package dev.mymouse.core.guide

import dev.mymouse.core.guide.PcAppNotice.SESSION_GAP_MS
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertTrue

/** El aviso de la app para Windows (docs/spec-v7.8-aviso-app-windows.md §3). */
class PcAppNoticeTest {
    private val hour = 60 * 60 * 1000L

    private fun sessions(n: Int, start: Long = 1_000L): PcAppNoticeState =
        (0 until n).fold(PcAppNoticeState()) { s, i -> PcAppNotice.onBluetoothConnected(s, start + i * hour) }

    @Test
    fun notBeforeTheThirdSession() {
        assertFalse(PcAppNotice.dueAfterConnected(sessions(1), tipsEnabled = true))
        assertFalse(PcAppNotice.dueAfterConnected(sessions(2), tipsEnabled = true))
        assertTrue(PcAppNotice.dueAfterConnected(sessions(3), tipsEnabled = true))
    }

    @Test
    fun reconnectionsWithinTenMinutesAreTheSameSession() {
        var s = PcAppNotice.onBluetoothConnected(PcAppNoticeState(), 1_000L)
        s = PcAppNotice.onBluetoothConnected(s, 1_000L + 60_000L)
        s = PcAppNotice.onBluetoothConnected(s, 1_000L + 5 * 60_000L)
        assertEquals(1, s.btSessions)
        s = PcAppNotice.onBluetoothConnected(s, 1_000L + 5 * 60_000L + SESSION_GAP_MS)
        assertEquals(2, s.btSessions)
    }

    @Test
    fun aLongSessionIsMeasuredFromItsEnd() {
        var s = PcAppNotice.onBluetoothConnected(PcAppNoticeState(), 1_000L)
        s = PcAppNotice.onBluetoothStillConnected(s, 1_000L + hour) // una hora de uso; sale a Ajustes
        s = PcAppNotice.onBluetoothConnected(s, 1_000L + hour + 60_000L) // vuelve al minuto
        assertEquals(1, s.btSessions)
    }

    @Test
    fun aClockGoingBackwardsStartsANewSession() {
        val s = PcAppNotice.onBluetoothConnected(PcAppNoticeState(btSessions = 1, btLastSessionAt = 10 * hour), 2 * hour)
        assertEquals(2, s.btSessions)
    }

    @Test
    fun theSessionCountStopsAtTheThreshold() {
        assertEquals(PcAppNotice.SESSIONS_NEEDED, sessions(10).btSessions)
    }

    @Test
    fun theToolboxNoticeSkipsTheWait() {
        assertTrue(PcAppNotice.dueAfterToolboxNotice(PcAppNoticeState(), tipsEnabled = true))
        assertTrue(PcAppNotice.dueAfterToolboxNotice(sessions(1), tipsEnabled = true))
    }

    @Test
    fun onlyOnce() {
        val shown = PcAppNotice.onShown(sessions(3))
        assertFalse(PcAppNotice.dueAfterConnected(shown, tipsEnabled = true))
        assertFalse(PcAppNotice.dueAfterToolboxNotice(shown, tipsEnabled = true))
        assertFalse(PcAppNotice.dueAfterConnected(PcAppNotice.onBluetoothConnected(shown, 100 * hour), tipsEnabled = true))
    }

    @Test
    fun neverWithTipsTurnedOff() {
        assertFalse(PcAppNotice.dueAfterConnected(sessions(3), tipsEnabled = false))
        assertFalse(PcAppNotice.dueAfterToolboxNotice(sessions(3), tipsEnabled = false))
    }

    @Test
    fun neverOnceThePcAppHasConnectedByCable() {
        val s = PcAppNotice.onPcAppConnected(sessions(3))
        assertFalse(PcAppNotice.dueAfterConnected(s, tipsEnabled = true))
        assertFalse(PcAppNotice.dueAfterToolboxNotice(s, tipsEnabled = true))
    }
}
