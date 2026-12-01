package dev.mymouse.core.guide

/**
 * El reparto de la pantalla de práctica (v7.7): la tarjeta del escritorio simulado mide lo justo para su relación de aspecto
 * (16:9) más un margen, y todo lo demás es del trackpad. Con topes: el escritorio no baja de un mínimo legible y el trackpad
 * tampoco. Las unidades son las que se quiera (dp en los tests) mientras todas las entradas usen la misma.
 */
object PracticeLayout {
    private const val ASPECT = PracticeDesktop.WIDTH / PracticeDesktop.HEIGHT

    /** Margen entre el borde de la tarjeta y el monitor (el mismo que dibuja `DesktopView`), en dp. */
    const val FRAME_DP = 6f

    /** Mínimos de cada pieza, en dp. */
    const val MIN_DESKTOP_DP = 140f
    const val MIN_PAD_DP = 240f

    /** En horizontal el escritorio no pasa de esta parte del ancho: el trackpad, que es donde se practica, se lleva más de la mitad. */
    const val MAX_DESKTOP_SHARE = 0.42f

    /** Ancho y alto de una tarjeta de escritorio, a partir del otro lado con la relación de aspecto del monitor. */
    fun heightForWidth(width: Float, frame: Float) = (width - 2 * frame) / ASPECT + 2 * frame
    fun widthForHeight(height: Float, frame: Float) = (height - 2 * frame) * ASPECT + 2 * frame

    /**
     * Vertical: el alto de la tarjeta del escritorio. Lo que pide su aspecto al ancho [width], sin quitarle al trackpad más de
     * lo que le deja su mínimo [minPad] (con [gap] entre ambos), y sin bajar de [minDesktop].
     */
    fun desktopHeight(total: Float, width: Float, gap: Float, frame: Float, minDesktop: Float, minPad: Float): Float {
        val natural = heightForWidth(width, frame)
        val room = total - gap - minPad
        return natural.coerceAtMost(room).coerceAtLeast(minDesktop).coerceAtMost((total - gap).coerceAtLeast(0f))
    }

    /** Horizontal: el ancho de la tarjeta del escritorio, con el mismo criterio sobre el ancho y el tope [MAX_DESKTOP_SHARE]. */
    fun desktopWidth(total: Float, height: Float, gap: Float, frame: Float, minDesktop: Float, minPad: Float): Float {
        val natural = widthForHeight(height, frame).coerceAtMost(total * MAX_DESKTOP_SHARE)
        val room = total - gap - minPad
        return natural.coerceAtMost(room).coerceAtLeast(minDesktop).coerceAtMost((total - gap).coerceAtLeast(0f))
    }
}

/**
 * Qué elementos del escritorio simulado se resaltan ahora (v7.7): el objetivo del paso en curso y lo que el usuario (o la demo)
 * tiene bajo el cursor o agarrado. Cuando el paso se completa, el en curso pasa al siguiente y el resalte se va con él.
 */
object ActiveElements {
    fun of(steps: List<StepProgress>, desktop: PracticeDesktop): Set<StepTarget> {
        val out = linkedSetOf<StepTarget>()
        steps.firstOrNull { it.state == StepState.CURRENT }?.step?.target?.let { if (it != StepTarget.NONE) out += it }
        val x = desktop.cursorX
        val y = desktop.cursorY
        if (desktop.dragging) out += StepTarget.ICON
        else if (Math.abs(x - desktop.iconX) <= PracticeDesktop.ICON_SIZE / 2 && Math.abs(y - desktop.iconY) <= PracticeDesktop.ICON_SIZE / 2) out += StepTarget.ICON
        if (PracticeDesktop.FOLDER.contains(x, y)) out += StepTarget.FOLDER
        if (PracticeDesktop.BUTTON.contains(x, y)) out += StepTarget.BUTTON
        if (PracticeDesktop.WINDOW_NOTES.contains(x, y)) out += StepTarget.NOTES_WINDOW
        if (PracticeDesktop.WINDOW_IMAGE.contains(x, y)) out += StepTarget.IMAGE_WINDOW
        if (Math.hypot((x - PracticeDesktop.TARGET_X).toDouble(), (y - PracticeDesktop.TARGET_Y).toDouble()) <= PracticeDesktop.TARGET_RADIUS) out += StepTarget.MOVE_TARGET
        return out
    }
}
