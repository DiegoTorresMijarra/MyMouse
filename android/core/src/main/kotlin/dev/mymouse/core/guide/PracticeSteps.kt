package dev.mymouse.core.guide

/** El color de un paso: el mismo que lleva el elemento del escritorio simulado al que se refiere (v7.3). */
enum class StepColor { GREEN, YELLOW, BLUE }

/** El elemento del escritorio simulado al que apunta un paso (se resalta con el color del paso). */
enum class StepTarget { NONE, MOVE_TARGET, BUTTON, NOTES_WINDOW, IMAGE_WINDOW, ICON, FOLDER }

/**
 * Los pasos numerados de cada reto de la zona de práctica. Los retos simples tienen un solo paso; los compuestos (clic derecho,
 * arrastrar, 3 y 4 dedos) varios. La app dibuja el texto, el número y el color; qué paso está hecho y cuál es el actual lo decide
 * [PracticeDesktop.stepsOf].
 */
enum class PracticeStep(val challenge: Challenge, val color: StepColor, val target: StepTarget) {
    MOVE_TO_TARGET(Challenge.MOVE, StepColor.GREEN, StepTarget.MOVE_TARGET),

    CLICK_AIM(Challenge.CLICK, StepColor.GREEN, StepTarget.BUTTON),
    CLICK_TAP(Challenge.CLICK, StepColor.YELLOW, StepTarget.BUTTON),

    RIGHT_AIM(Challenge.RIGHT_CLICK, StepColor.GREEN, StepTarget.NOTES_WINDOW),
    RIGHT_TAP(Challenge.RIGHT_CLICK, StepColor.YELLOW, StepTarget.NOTES_WINDOW),

    SCROLL_DOWN(Challenge.SCROLL, StepColor.GREEN, StepTarget.NOTES_WINDOW),

    DRAG_GRAB(Challenge.DRAG, StepColor.GREEN, StepTarget.ICON),
    DRAG_DROP(Challenge.DRAG, StepColor.YELLOW, StepTarget.FOLDER),

    ZOOM_PINCH(Challenge.ZOOM, StepColor.GREEN, StepTarget.IMAGE_WINDOW),

    THREE_UP(Challenge.THREE_FINGERS, StepColor.GREEN, StepTarget.NONE),
    THREE_DOWN(Challenge.THREE_FINGERS, StepColor.YELLOW, StepTarget.NONE),
    THREE_SIDE(Challenge.THREE_FINGERS, StepColor.BLUE, StepTarget.NONE),

    FOUR_OPEN(Challenge.FOUR_FINGERS, StepColor.GREEN, StepTarget.NONE),
    FOUR_CLOSE(Challenge.FOUR_FINGERS, StepColor.YELLOW, StepTarget.NONE),

    SHAPE_DRAW(Challenge.SHAPE, StepColor.GREEN, StepTarget.NONE);

    companion object {
        fun of(challenge: Challenge): List<PracticeStep> = entries.filter { it.challenge == challenge }
    }
}

/** Cómo va un paso: hecho, el que toca ahora o pendiente. */
enum class StepState { DONE, CURRENT, PENDING }

data class StepProgress(val step: PracticeStep, val state: StepState)
