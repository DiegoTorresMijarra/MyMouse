package dev.mymouse.core.guide

/**
 * Lo que hay que recordar para el aviso de la app para Windows (docs/spec-v7.8-aviso-app-windows.md §3.4).
 * [btSessions] deja de contar al llegar a [PcAppNotice.SESSIONS_NEEDED]. [btLastSessionAt]: la última vez que se vio conectado.
 */
data class PcAppNoticeState(
    val btSessions: Int = 0,
    val btLastSessionAt: Long = 0,
    val shown: Boolean = false,
    val pcAppConnected: Boolean = false,
)

/**
 * Cuándo toca avisar de que existe MyMouse para Windows (spec v7.8 §3.1). Lógica pura: la app guarda el estado, mide los 30 s
 * conectado, mira que no haya dedos ni teclado abierto y dibuja la tarjeta.
 */
object PcAppNotice {
    /** El aviso sale a partir de esta sesión con el Bluetooth conectado (la primera es para aprender). */
    const val SESSIONS_NEEDED = 3

    /** Las reconexiones con menos de esta separación cuentan como la misma sesión. */
    const val SESSION_GAP_MS = 10 * 60 * 1000L

    /** Tiempo seguido conectado antes de mostrarlo. */
    const val CONNECTED_MS = 30_000L

    /** El transporte Bluetooth acaba de conectar en [nowMs]. */
    fun onBluetoothConnected(s: PcAppNoticeState, nowMs: Long): PcAppNoticeState {
        val newSession = s.btLastSessionAt == 0L || nowMs - s.btLastSessionAt >= SESSION_GAP_MS || nowMs < s.btLastSessionAt
        val sessions = if (newSession) (s.btSessions + 1).coerceAtMost(SESSIONS_NEEDED) else s.btSessions
        return s.copy(btSessions = sessions, btLastSessionAt = nowMs)
    }

    /**
     * Sigue conectado en [nowMs] (al salir de la pantalla o al desconectar). Las reconexiones se miden desde aquí, así que volver
     * de Ajustes tras una hora de uso seguido no cuenta como sesión nueva.
     */
    fun onBluetoothStillConnected(s: PcAppNoticeState, nowMs: Long): PcAppNoticeState =
        if (nowMs > s.btLastSessionAt) s.copy(btLastSessionAt = nowMs) else s

    /** La app del PC se ha conectado por cable: ya la tiene y no hace falta avisar nunca. */
    fun onPcAppConnected(s: PcAppNoticeState): PcAppNoticeState = s.copy(pcAppConnected = true)

    /** Se ha mostrado (se cierre como se cierre, no vuelve a salir). */
    fun onShown(s: PcAppNoticeState): PcAppNoticeState = s.copy(shown = true)

    private fun eligible(s: PcAppNoticeState, tipsEnabled: Boolean) = tipsEnabled && !s.shown && !s.pcAppConnected

    /** ¿Toca mostrarlo tras [CONNECTED_MS] conectado por Bluetooth? */
    fun dueAfterConnected(s: PcAppNoticeState, tipsEnabled: Boolean): Boolean =
        eligible(s, tipsEnabled) && s.btSessions >= SESSIONS_NEEDED

    /** ¿Toca mostrarlo tras el aviso de «la toolbox solo funciona por USB»? (atajo por contexto, sin esperar a la 3.ª sesión). */
    fun dueAfterToolboxNotice(s: PcAppNoticeState, tipsEnabled: Boolean): Boolean = eligible(s, tipsEnabled)
}
