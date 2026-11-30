package dev.mymouse.core.guide

import dev.mymouse.core.gesture.OutputAction
import dev.mymouse.core.gesture.OutputAction.Button
import dev.mymouse.core.gesture.OutputAction.PointerMove
import dev.mymouse.core.gesture.OutputAction.Scroll
import dev.mymouse.core.gesture.OutputAction.SystemGesture
import dev.mymouse.core.gesture.OutputAction.Zoom
import dev.mymouse.core.gesture.TouchInput
import dev.mymouse.core.gesture.TouchInput.Down
import dev.mymouse.core.gesture.TouchInput.Up
import dev.mymouse.core.gesture.TrackpadConfig
import dev.mymouse.core.gesture.TrackpadEngine
import dev.mymouse.core.protocol.MouseButton.LEFT
import dev.mymouse.core.protocol.MouseButton.RIGHT
import dev.mymouse.core.protocol.SystemGestureCommand
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertNull
import kotlin.test.assertTrue

/** Los retos de la zona de práctica (docs/spec-v7-guia.md §2.6). */
class PracticeDesktopTest {
    private val d = PracticeDesktop(shapesEnabled = true)

    /** Lleva el cursor a un punto con un solo movimiento. */
    private fun moveTo(x: Float, y: Float) = d.onAction(PointerMove((x - d.cursorX).toInt(), (y - d.cursorY).toInt()))

    @Test
    fun moveIsDoneOnReachingTheTarget() {
        assertTrue(moveTo(PracticeDesktop.TARGET_X - 200, PracticeDesktop.TARGET_Y).isEmpty())
        assertEquals(listOf(Challenge.MOVE), moveTo(PracticeDesktop.TARGET_X + 20, PracticeDesktop.TARGET_Y))
    }

    @Test
    fun theCursorStaysInsideTheMonitor() {
        d.onAction(PointerMove(100_000, -100_000))
        assertEquals(PracticeDesktop.WIDTH, d.cursorX)
        assertEquals(0f, d.cursorY)
    }

    @Test
    fun clickNeedsTheCursorOnTheButton() {
        moveTo(100f, 100f)
        assertTrue(d.onAction(Button(LEFT, true)).isEmpty())
        d.onAction(Button(LEFT, false))
        moveTo(PracticeDesktop.BUTTON.centerX, PracticeDesktop.BUTTON.centerY)
        assertEquals(listOf(Challenge.CLICK), d.onAction(Button(LEFT, true)))
    }

    @Test
    fun rightClickOpensTheMenuOnlyOverAWindow() {
        moveTo(PracticeDesktop.BUTTON.centerX, PracticeDesktop.BUTTON.centerY)
        assertTrue(d.onAction(Button(RIGHT, true)).isEmpty())
        assertNull(d.menuAt)
        moveTo(PracticeDesktop.WINDOW_IMAGE.centerX, PracticeDesktop.WINDOW_IMAGE.centerY)
        assertEquals(listOf(Challenge.RIGHT_CLICK), d.onAction(Button(RIGHT, true)))
        assertEquals(d.cursorX to d.cursorY, d.menuAt)
        d.onAction(Button(LEFT, true)) // un clic izquierdo lo cierra
        assertNull(d.menuAt)
    }

    @Test
    fun scrollIsDoneAtTheEndOfTheText() {
        // Con scroll natural, los dedos hacia arriba dan rueda negativa y el texto avanza.
        repeat(19) { assertTrue(d.onAction(Scroll(-120, 0)).isEmpty()) }
        assertEquals(listOf(Challenge.SCROLL), d.onAction(Scroll(-120, 0)))
        assertEquals(PracticeDesktop.SCROLL_LENGTH, d.scrollPos)
        d.onAction(Scroll(10_000, 0)) // y se puede volver arriba
        assertEquals(0, d.scrollPos)
    }

    @Test
    fun dragNeedsToDropTheIconOnTheFolder() {
        moveTo(PracticeDesktop.ICON.centerX, PracticeDesktop.ICON.centerY)
        d.onAction(Button(LEFT, true))
        assertTrue(d.dragging)
        moveTo(100f, 400f) // fuera de la carpeta
        assertTrue(d.onAction(Button(LEFT, false)).isEmpty())
        assertEquals(PracticeDesktop.ICON.centerX, d.iconX) // el icono vuelve a su sitio

        moveTo(PracticeDesktop.ICON.centerX, PracticeDesktop.ICON.centerY)
        d.onAction(Button(LEFT, true))
        moveTo(PracticeDesktop.FOLDER.centerX, PracticeDesktop.FOLDER.centerY)
        assertEquals(PracticeDesktop.FOLDER.centerX, d.iconX) // el icono sigue al cursor
        assertEquals(listOf(Challenge.DRAG), d.onAction(Button(LEFT, false)))
    }

    @Test
    fun zoomNeedsAFewSteps() {
        assertTrue(d.onAction(Zoom(100)).isEmpty())
        assertEquals(listOf(Challenge.ZOOM), d.onAction(Zoom(150)))
        assertTrue(d.imageScale > 1f)
    }

    @Test
    fun zoomingOutAlsoCounts() {
        assertEquals(listOf(Challenge.ZOOM), d.onAction(Zoom(-300)))
        assertTrue(d.imageScale < 1f)
    }

    @Test
    fun threeFingersNeedUpDownAndSide() {
        assertTrue(d.onAction(SystemGesture(SystemGestureCommand.TASK_VIEW)).isEmpty())
        assertTrue(d.onAction(SystemGesture(SystemGestureCommand.SHOW_DESKTOP)).isEmpty())
        val front = d.frontWindow
        assertEquals(listOf(Challenge.THREE_FINGERS), d.onAction(SystemGesture(SystemGestureCommand.APP_SWITCH_NEXT)))
        assertTrue(d.frontWindow != front, "el cambio de app trae la otra ventana")
    }

    @Test
    fun fourFingersNeedToOpenAndCloseTheKeyboard() {
        assertTrue(d.onAction(OutputAction.FourFingerDoubleTap).isEmpty())
        assertTrue(d.keyboardOpen)
        assertEquals(listOf(Challenge.FOUR_FINGERS), d.onAction(OutputAction.FourFingerDoubleTap))
        assertFalse(d.keyboardOpen)
    }

    @Test
    fun theShapeChallengeOnlyExistsWithEnabledShapes() {
        assertTrue(Challenge.SHAPE in d.challenges)
        assertEquals(listOf(Challenge.SHAPE), d.onAction(OutputAction.Gesture("circle", 0.9f)))

        val without = PracticeDesktop(shapesEnabled = false)
        assertFalse(Challenge.SHAPE in without.challenges)
        assertTrue(without.onAction(OutputAction.Gesture("circle", 0.9f)).isEmpty())
    }

    @Test
    fun allDoneWhenEveryAvailableChallengeIsDone() {
        val without = PracticeDesktop(shapesEnabled = false, initiallyDone = Challenge.available(false).toSet())
        assertTrue(without.allDone)
        assertFalse(PracticeDesktop(shapesEnabled = true, initiallyDone = Challenge.available(false).toSet()).allDone)
    }

    @Test
    fun theProgressIsSavedAsText() {
        val set = setOf(Challenge.CLICK, Challenge.MOVE)
        assertEquals("move,click", Challenge.format(set))
        assertEquals(set, Challenge.parse("click, move,algo-desconocido"))
        assertEquals(emptySet(), Challenge.parse(null))
    }

    // ---- De punta a punta, con el motor real del trackpad ----

    private val engine = TrackpadEngine(TrackpadConfig(acceleration = 0f, tapToDrag = false), recognizer = null)

    private fun feed(vararg events: TouchInput) = events.flatMap { engine.onTouch(it) }.flatMap { d.onAction(it) }

    @Test
    fun aRealTapOnTheButtonPassesTheClickChallenge() {
        moveTo(PracticeDesktop.BUTTON.centerX, PracticeDesktop.BUTTON.centerY)
        assertEquals(listOf(Challenge.CLICK), feed(Down(0, 100f, 100f, 0), Up(0, 100f, 100f, 60)))
    }

    @Test
    fun aRealTwoFingerTapPassesTheRightClickChallenge() {
        assertEquals(
            listOf(Challenge.RIGHT_CLICK),
            feed(Down(0, 100f, 100f, 0), Down(1, 150f, 100f, 10), Up(0, 100f, 100f, 80), Up(1, 150f, 100f, 90)),
        )
    }

    @Test
    fun aRealFourFingerDoubleTapOpensAndClosesTheKeyboard() {
        fun tap(t0: Long) = arrayOf(
            *Array(4) { Down(it, 100f + it * 100f, 300f, t0 + it * 20L) },
            *Array(4) { Up(it, 100f + it * 100f, 300f, t0 + 150 + it * 5L) },
        )
        feed(*tap(0))
        feed(*tap(370))
        assertTrue(d.keyboardOpen)
        feed(*tap(1_000))
        feed(*tap(1_370))
        assertFalse(d.keyboardOpen)
        assertTrue(Challenge.FOUR_FINGERS in d.done)
    }

    // ---- v7.3: retos opcionales y pasos numerados ----

    @Test
    fun threeFingersIsTheOnlyOptionalChallenge() {
        assertEquals(listOf(Challenge.THREE_FINGERS), Challenge.entries.filter { it.optional })
        assertFalse(Challenge.THREE_FINGERS in Challenge.required(shapesEnabled = true))
        assertTrue(Challenge.THREE_FINGERS in Challenge.available(shapesEnabled = true))
    }

    @Test
    fun thePracticeIsCompleteWithoutTheOptionalChallenge() {
        val everythingButThree = Challenge.available(true).filter { it != Challenge.THREE_FINGERS }.toSet()
        val d = PracticeDesktop(shapesEnabled = true, initiallyDone = everythingButThree)
        assertTrue(d.allDone)
        assertFalse(Challenge.THREE_FINGERS in d.done)
        assertEquals(Challenge.THREE_FINGERS, d.nextPending()) // sigue ofreciéndose hasta que se salta
    }

    @Test
    fun anOptionalChallengeCanBeSkippedButARequiredOneCannot() {
        assertFalse(d.skip(Challenge.CLICK))
        assertTrue(d.skip(Challenge.THREE_FINGERS))
        assertEquals(setOf(Challenge.THREE_FINGERS), d.skipped)
        assertEquals(Challenge.MOVE, d.nextPending())
        d.unskip(Challenge.THREE_FINGERS)
        assertTrue(d.skipped.isEmpty())
    }

    @Test
    fun nextPendingPassesOverTheSkippedChallenge() {
        val almost = Challenge.available(true).filter { it != Challenge.THREE_FINGERS && it != Challenge.FOUR_FINGERS }.toSet()
        val d = PracticeDesktop(shapesEnabled = true, initiallyDone = almost)
        assertEquals(Challenge.THREE_FINGERS, d.nextPending())
        d.skip(Challenge.THREE_FINGERS)
        assertEquals(Challenge.FOUR_FINGERS, d.nextPending())
    }

    @Test
    fun aSkippedChallengeThatIsDoneAnywayStopsBeingSkipped() {
        d.skip(Challenge.THREE_FINGERS)
        d.onAction(SystemGesture(SystemGestureCommand.TASK_VIEW))
        d.onAction(SystemGesture(SystemGestureCommand.SHOW_DESKTOP))
        d.onAction(SystemGesture(SystemGestureCommand.APP_SWITCH_NEXT))
        assertTrue(Challenge.THREE_FINGERS in d.done)
        assertTrue(d.skipped.isEmpty())
    }

    @Test
    fun aDoneChallengeCannotBeSkipped() {
        d.onAction(SystemGesture(SystemGestureCommand.TASK_VIEW))
        d.onAction(SystemGesture(SystemGestureCommand.SHOW_DESKTOP))
        d.onAction(SystemGesture(SystemGestureCommand.APP_SWITCH_NEXT))
        assertFalse(d.skip(Challenge.THREE_FINGERS))
    }

    private fun states(c: Challenge) = d.stepsOf(c).map { it.state }

    @Test
    fun everyChallengeHasAtLeastOneStep() {
        for (c in Challenge.entries) assertTrue(PracticeStep.of(c).isNotEmpty(), c.name)
    }

    @Test
    fun dragIsExplainedInTwoColouredSteps() {
        val steps = PracticeStep.of(Challenge.DRAG)
        assertEquals(listOf(StepColor.GREEN, StepColor.YELLOW), steps.map { it.color })
        assertEquals(listOf(StepTarget.ICON, StepTarget.FOLDER), steps.map { it.target })
        assertEquals(listOf(StepState.CURRENT, StepState.PENDING), states(Challenge.DRAG))

        moveTo(PracticeDesktop.ICON.centerX, PracticeDesktop.ICON.centerY)
        d.onAction(Button(LEFT, true)) // se coge el icono: paso 1 hecho, toca el 2
        assertEquals(listOf(StepState.DONE, StepState.CURRENT), states(Challenge.DRAG))

        moveTo(PracticeDesktop.FOLDER.centerX, PracticeDesktop.FOLDER.centerY)
        d.onAction(Button(LEFT, false))
        assertEquals(listOf(StepState.DONE, StepState.DONE), states(Challenge.DRAG))
    }

    @Test
    fun clickAndRightClickStepsFollowTheCursor() {
        assertEquals(listOf(StepState.CURRENT, StepState.PENDING), states(Challenge.CLICK))
        moveTo(PracticeDesktop.BUTTON.centerX, PracticeDesktop.BUTTON.centerY)
        assertEquals(listOf(StepState.DONE, StepState.CURRENT), states(Challenge.CLICK))
        moveTo(PracticeDesktop.WINDOW_NOTES.centerX, PracticeDesktop.WINDOW_NOTES.centerY)
        assertEquals(listOf(StepState.DONE, StepState.CURRENT), states(Challenge.RIGHT_CLICK))
    }

    @Test
    fun threeFingerStepsTickOffInAnyOrder() {
        assertEquals(listOf(StepState.CURRENT, StepState.PENDING, StepState.PENDING), states(Challenge.THREE_FINGERS))
        d.onAction(SystemGesture(SystemGestureCommand.APP_SWITCH_NEXT))
        assertEquals(listOf(StepState.CURRENT, StepState.PENDING, StepState.DONE), states(Challenge.THREE_FINGERS))
    }

    @Test
    fun aSkippedChallengeHasNoCurrentStep() {
        d.skip(Challenge.THREE_FINGERS)
        assertEquals(List(3) { StepState.PENDING }, states(Challenge.THREE_FINGERS))
    }

    @Test
    fun aDoneChallengeHasAllItsStepsDone() {
        moveTo(PracticeDesktop.TARGET_X, PracticeDesktop.TARGET_Y)
        assertEquals(listOf(StepState.DONE), states(Challenge.MOVE))
    }
}
