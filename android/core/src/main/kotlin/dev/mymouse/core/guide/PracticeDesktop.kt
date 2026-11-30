package dev.mymouse.core.guide

import dev.mymouse.core.gesture.OutputAction
import dev.mymouse.core.protocol.MouseButton
import dev.mymouse.core.protocol.SystemGestureCommand

/** Rectángulo en píxeles del escritorio simulado. */
data class DesktopRect(val left: Float, val top: Float, val right: Float, val bottom: Float) {
    fun contains(x: Float, y: Float) = x in left..right && y in top..bottom
    val centerX get() = (left + right) / 2
    val centerY get() = (top + bottom) / 2
}

/**
 * El escritorio simulado de la zona de práctica (docs/spec-v7-guia.md §2.6): un monitor de [WIDTH]×[HEIGHT] píxeles con el
 * mismo tamaño que el real, para que el cursor se mueva igual. Recibe lo que decide el `TrackpadEngine` (las mismas acciones
 * que irían al PC) y decide qué retos se han superado. La app solo dibuja lo que expone aquí.
 */
class PracticeDesktop(private val shapesEnabled: Boolean, initiallyDone: Set<Challenge> = emptySet()) {
    private val _done = initiallyDone.toMutableSet()
    val done: Set<Challenge> get() = _done

    /** Los retos que se pueden superar en esta práctica. */
    val challenges: List<Challenge> = Challenge.available(shapesEnabled)

    /** Los retos opcionales que se han saltado (solo de esta sesión de práctica): no se piden ni cuentan. */
    private val _skipped = mutableSetOf<Challenge>()
    val skipped: Set<Challenge> get() = _skipped

    /** Los que hay que superar: los opcionales (los de 3 dedos, que el sistema puede quitarle a la app) no cuentan. */
    val required: List<Challenge> = Challenge.required(shapesEnabled)

    /** La práctica está completa cuando están todos los retos obligatorios; los opcionales pueden quedar sin hacer. */
    val allDone: Boolean get() = required.all { it in _done }

    /** El primer reto sin superar ni saltar, en el orden de la lista. */
    fun nextPending(): Challenge? = challenges.firstOrNull { it !in _done && it !in _skipped }

    /** Salta un reto opcional. Devuelve false si no se puede (es obligatorio o ya está superado). */
    fun skip(c: Challenge): Boolean {
        if (!c.optional || c !in challenges || c in _done) return false
        _skipped += c
        return true
    }

    /** Vuelve a pedir un reto que se había saltado. */
    fun unskip(c: Challenge) {
        _skipped -= c
    }

    var cursorX = WINDOW_NOTES.centerX
        private set
    var cursorY = WINDOW_NOTES.centerY
        private set

    /** Texto con scroll: posición en unidades de rueda (0 = arriba, [SCROLL_LENGTH] = el final). */
    var scrollPos = 0
        private set

    /** Zoom acumulado de la imagen en unidades de rueda (positivo = acercar). */
    var zoomUnits = 0
        private set

    /** Escala visible de la imagen, de 0,5 a 3. */
    val imageScale: Float get() = Math.pow(2.0, (zoomUnits / ZOOM_UNITS_PER_DOUBLING).toDouble()).toFloat().coerceIn(0.5f, 3f)

    /** Ventana de delante (0 = notas, 1 = imagen): la cambia el gesto de 3 dedos de lado. */
    var frontWindow = 0
        private set

    /** Menú contextual abierto: esquina superior izquierda. Null si está cerrado. */
    var menuAt: Pair<Float, Float>? = null
        private set

    /** Icono que se arrastra: su centro. Vuelve a su sitio si se suelta fuera de la carpeta. */
    var iconX = ICON.centerX
        private set
    var iconY = ICON.centerY
        private set
    var dragging = false
        private set

    /** ¿Está abierto el teclado simulado? (4 dedos, doble toque). */
    var keyboardOpen = false
        private set

    /** Lo visto del gesto de 3 dedos: arriba, abajo y de lado. */
    var seenThreeUp = false
        private set
    var seenThreeDown = false
        private set
    var seenThreeSide = false
        private set

    /** Un aviso de lo último que ha pasado (para mostrarlo bajo el monitor): clave de texto de la app, o null. */
    var lastEvent: Event? = null
        private set

    enum class Event { TASK_VIEW, SHOW_DESKTOP, APP_SWITCH, KEYBOARD_OPEN, KEYBOARD_CLOSE, MENU_OPEN, DROPPED, SHAPE }

    /** Aplica una acción del motor y devuelve los retos que se superan con ella. */
    fun onAction(action: OutputAction): List<Challenge> {
        val before = _done.toSet()
        when (action) {
            is OutputAction.PointerMove -> {
                cursorX = (cursorX + action.dx).coerceIn(0f, WIDTH)
                cursorY = (cursorY + action.dy).coerceIn(0f, HEIGHT)
                if (dragging) {
                    iconX = cursorX
                    iconY = cursorY
                }
                if (Math.hypot((cursorX - TARGET_X).toDouble(), (cursorY - TARGET_Y).toDouble()) <= TARGET_RADIUS) complete(Challenge.MOVE)
            }

            is OutputAction.Button -> onButton(action)
            is OutputAction.Scroll -> {
                // Positivo = rueda hacia arriba: el texto sube y se ve lo de antes.
                scrollPos = (scrollPos - action.vertical).coerceIn(0, SCROLL_LENGTH)
                if (scrollPos >= SCROLL_LENGTH) complete(Challenge.SCROLL)
            }

            is OutputAction.Zoom -> {
                zoomUnits = (zoomUnits + action.delta).coerceIn(-ZOOM_LIMIT, ZOOM_LIMIT)
                if (kotlin.math.abs(zoomUnits) >= ZOOM_GOAL) complete(Challenge.ZOOM)
            }

            is OutputAction.SystemGesture -> onSystemGesture(action.command)
            OutputAction.FourFingerDoubleTap -> {
                keyboardOpen = !keyboardOpen
                lastEvent = if (keyboardOpen) Event.KEYBOARD_OPEN else Event.KEYBOARD_CLOSE
                if (!keyboardOpen && openedKeyboard) complete(Challenge.FOUR_FINGERS)
                if (keyboardOpen) openedKeyboard = true
            }

            is OutputAction.Gesture -> if (shapesEnabled) {
                lastEvent = Event.SHAPE
                complete(Challenge.SHAPE)
            }

            else -> Unit
        }
        return Challenge.entries.filter { it in _done && it !in before }
    }

    private var openedKeyboard = false

    private fun onButton(a: OutputAction.Button) {
        when (a.button) {
            MouseButton.LEFT -> if (a.pressed) {
                menuAt = null
                if (BUTTON.contains(cursorX, cursorY)) complete(Challenge.CLICK)
                if (Math.abs(cursorX - iconX) <= ICON_SIZE / 2 && Math.abs(cursorY - iconY) <= ICON_SIZE / 2) dragging = true
            } else if (dragging) {
                dragging = false
                if (FOLDER.contains(iconX, iconY)) {
                    lastEvent = Event.DROPPED
                    complete(Challenge.DRAG)
                }
                iconX = ICON.centerX // vuelve a su sitio para poder repetirlo
                iconY = ICON.centerY
            }

            MouseButton.RIGHT -> if (a.pressed && (WINDOW_NOTES.contains(cursorX, cursorY) || WINDOW_IMAGE.contains(cursorX, cursorY))) {
                menuAt = cursorX to cursorY
                lastEvent = Event.MENU_OPEN
                complete(Challenge.RIGHT_CLICK)
            }

            MouseButton.MIDDLE -> Unit
        }
    }

    private fun onSystemGesture(c: SystemGestureCommand) {
        when (c) {
            SystemGestureCommand.TASK_VIEW -> {
                seenThreeUp = true
                lastEvent = Event.TASK_VIEW
            }

            SystemGestureCommand.SHOW_DESKTOP -> {
                seenThreeDown = true
                lastEvent = Event.SHOW_DESKTOP
            }

            SystemGestureCommand.APP_SWITCH_NEXT, SystemGestureCommand.APP_SWITCH_PREVIOUS -> {
                seenThreeSide = true
                frontWindow = 1 - frontWindow
                lastEvent = Event.APP_SWITCH
            }

            SystemGestureCommand.APP_SWITCH_START, SystemGestureCommand.APP_SWITCH_END -> Unit
        }
        if (seenThreeUp && seenThreeDown && seenThreeSide) complete(Challenge.THREE_FINGERS)
    }

    private fun complete(c: Challenge) {
        if (c in challenges) {
            _done += c
            _skipped -= c
        }
    }

    /**
     * Los pasos de un reto con su estado, para dibujarlos numerados y de color. Un reto superado los tiene todos hechos; uno
     * saltado, todos pendientes y ninguno actual. En los demás, el actual es el primero que falta.
     */
    fun stepsOf(c: Challenge): List<StepProgress> {
        val steps = PracticeStep.of(c)
        val finished = c in _done
        val doneFlags = steps.map { finished || stepDone(it) }
        val current = if (finished || c in _skipped) -1 else doneFlags.indexOfFirst { !it }
        return steps.mapIndexed { i, step ->
            StepProgress(step, if (doneFlags[i]) StepState.DONE else if (i == current) StepState.CURRENT else StepState.PENDING)
        }
    }

    /** Pasos que se pueden ver hechos antes de acabar el reto (el último paso se da por hecho al superarlo). */
    private fun stepDone(s: PracticeStep): Boolean = when (s) {
        PracticeStep.CLICK_AIM -> BUTTON.contains(cursorX, cursorY)
        PracticeStep.RIGHT_AIM -> WINDOW_NOTES.contains(cursorX, cursorY) || WINDOW_IMAGE.contains(cursorX, cursorY)
        PracticeStep.DRAG_GRAB -> dragging
        PracticeStep.THREE_UP -> seenThreeUp
        PracticeStep.THREE_DOWN -> seenThreeDown
        PracticeStep.THREE_SIDE -> seenThreeSide
        PracticeStep.FOUR_OPEN -> openedKeyboard
        else -> false
    }

    companion object {
        const val WIDTH = 1920f
        const val HEIGHT = 1080f

        /** Una ventana con texto largo (scroll y clic derecho) y otra con una imagen (zoom). */
        val WINDOW_NOTES = DesktopRect(80f, 110f, 900f, 650f)
        val WINDOW_IMAGE = DesktopRect(1000f, 110f, 1820f, 650f)

        /** Franja de abajo: icono, carpeta, botón y diana. */
        const val ICON_SIZE = 110f
        val ICON = DesktopRect(110f, 800f, 110f + ICON_SIZE, 800f + ICON_SIZE)
        val FOLDER = DesktopRect(430f, 780f, 590f, 940f)
        val BUTTON = DesktopRect(760f, 810f, 1020f, 920f)
        const val TARGET_X = 1560f
        const val TARGET_Y = 870f
        const val TARGET_RADIUS = 70f

        /** Unidades de rueda del texto entero: 20 pasos de 120. */
        const val SCROLL_LENGTH = 120 * 20
        const val ZOOM_UNITS_PER_DOUBLING = 660f * 0.693f
        const val ZOOM_GOAL = 240
        const val ZOOM_LIMIT = 1_500
    }
}
