package dev.mymouse.core.guide

import dev.mymouse.core.guide.PracticePhase.DEMO
import dev.mymouse.core.guide.PracticePhase.DONE
import dev.mymouse.core.guide.PracticePhase.INTRO
import dev.mymouse.core.guide.PracticePhase.SKIPPED
import dev.mymouse.core.guide.PracticePhase.USER_TURN
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertNull
import kotlin.test.assertTrue

/** La máquina de estados de la zona de práctica: Intro → Demo → Turno del usuario → Hecho o Saltado. */
class PracticeFlowTest {
    private val all = Challenge.available(shapesEnabled = false)
    private fun flow(done: Set<Challenge> = emptySet(), start: Challenge? = null) = PracticeFlow(all, done, start)

    @Test
    fun itStartsInTheIntroOfTheFirstGestureThatIsMissing() {
        val f = flow()
        assertEquals(Challenge.MOVE, f.challenge)
        assertEquals(INTRO, f.phase)
        assertTrue(f.acceptsTouch)
        assertFalse(f.showsTemplate)
        assertEquals(Challenge.CLICK, flow(done = setOf(Challenge.MOVE)).challenge)
        assertEquals(Challenge.ZOOM, flow(start = Challenge.ZOOM).challenge)
    }

    @Test
    fun playRunsTheDemoAndThenItIsTheUsersTurn() {
        val f = flow()
        f.play()
        assertEquals(DEMO, f.phase)
        assertFalse(f.acceptsTouch)
        assertFalse(f.showsTemplate)
        f.demoFinished()
        assertEquals(USER_TURN, f.phase)
        assertTrue(f.acceptsTouch)
        assertTrue(f.showsTemplate)
    }

    @Test
    fun theDemoCanBeRepeatedFromAnyPhase() {
        val f = flow()
        f.play()
        f.demoFinished()
        val runs = f.demoRuns
        f.repeatDemo()
        assertEquals(DEMO, f.phase)
        assertEquals(runs + 1, f.demoRuns)
        f.demoFinished()
        f.completed(Challenge.MOVE)
        assertEquals(DONE, f.phase)
        f.repeatDemo()
        assertEquals(DEMO, f.phase)
    }

    @Test
    fun cancellingTheDemoGoesBackToTheIntro() {
        val f = flow()
        f.play()
        f.cancelDemo()
        assertEquals(INTRO, f.phase)
        f.completed(Challenge.MOVE)
        f.cancelDemo()
        assertEquals(DONE, f.phase) // fuera de la demo no hace nada
    }

    @Test
    fun demoFinishedOutsideTheDemoDoesNothing() {
        val f = flow()
        f.demoFinished()
        assertEquals(INTRO, f.phase)
    }

    @Test
    fun doingTheGestureEndsTheTurnWhetherOrNotTheDemoWasWatched() {
        val f = flow()
        f.completed(Challenge.MOVE) // sin pulsar Play
        assertEquals(DONE, f.phase)
        assertTrue(Challenge.MOVE in f.done)
        assertFalse(f.showsTemplate)
    }

    @Test
    fun anotherGestureDoneByAccidentIsRememberedButDoesNotChangeTheCurrentOne() {
        val f = flow()
        f.play()
        f.demoFinished()
        f.completed(Challenge.ZOOM)
        assertEquals(USER_TURN, f.phase)
        assertEquals(Challenge.MOVE, f.challenge)
        assertTrue(Challenge.ZOOM in f.done)
    }

    @Test
    fun nextOnlyWorksOnceTheGestureIsDoneAndGoesToTheNextOne() {
        val f = flow()
        assertFalse(f.canNext)
        assertFalse(f.next())
        f.completed(Challenge.MOVE)
        assertTrue(f.canNext)
        assertTrue(f.next())
        assertEquals(Challenge.CLICK, f.challenge)
        assertEquals(INTRO, f.phase)
    }

    @Test
    fun nextPassesOverGesturesAlreadyDone() {
        val f = flow(done = setOf(Challenge.CLICK, Challenge.RIGHT_CLICK))
        f.completed(Challenge.MOVE)
        f.next()
        assertEquals(Challenge.SCROLL, f.challenge)
    }

    @Test
    fun skipMovesOnWithoutCountingAsDone() {
        val f = flow()
        assertTrue(f.skip())
        assertEquals(Challenge.CLICK, f.challenge)
        assertEquals(INTRO, f.phase)
        assertEquals(setOf(Challenge.MOVE), f.skipped)
        assertFalse(Challenge.MOVE in f.done)
    }

    @Test
    fun skippedGesturesComeBackWhenNothingElseIsLeft() {
        val f = flow(done = all.toSet() - Challenge.MOVE - Challenge.FOUR_FINGERS, start = Challenge.MOVE)
        f.skip() // salta MOVE: queda FOUR_FINGERS
        assertEquals(Challenge.FOUR_FINGERS, f.challenge)
        f.skip() // salta FOUR_FINGERS: solo queda MOVE, que estaba saltado
        assertEquals(Challenge.MOVE, f.challenge)
        assertEquals(setOf(Challenge.MOVE, Challenge.FOUR_FINGERS), f.skipped)
    }

    @Test
    fun skippingTheOnlyGestureLeftEndsInSkipped() {
        val f = flow(done = all.toSet() - Challenge.MOVE, start = Challenge.MOVE)
        assertFalse(f.canSkip)
        assertFalse(f.skip())
        assertEquals(SKIPPED, f.phase)
        assertEquals(Challenge.MOVE, f.challenge)
        assertNull(f.target())
    }

    @Test
    fun aSkippedGestureThatIsDoneAnywayStopsBeingSkipped() {
        val f = flow()
        f.skip()
        f.completed(Challenge.MOVE)
        assertTrue(f.skipped.isEmpty())
    }

    @Test
    fun selectingAGestureAsksForItAgainFromTheIntro() {
        val f = flow()
        f.skip()
        f.select(Challenge.MOVE)
        assertEquals(Challenge.MOVE, f.challenge)
        assertEquals(INTRO, f.phase)
        assertTrue(f.skipped.isEmpty())
        f.play()
        f.select(Challenge.DRAG)
        assertEquals(INTRO, f.phase) // elegir otro corta la demo
    }

    @Test
    fun backGoesToThePreviousGestureAndStopsAtTheFirst() {
        val f = flow(start = Challenge.SCROLL)
        f.play()
        assertTrue(f.canBack)
        assertTrue(f.back())
        assertEquals(Challenge.RIGHT_CLICK, f.challenge)
        assertEquals(INTRO, f.phase)
        f.select(Challenge.MOVE)
        assertFalse(f.canBack)
        assertFalse(f.back())
        assertEquals(Challenge.MOVE, f.challenge)
    }

    @Test
    fun goingBackDoesNotMarkAnythingAsSkippedOrDone() {
        val f = flow(start = Challenge.CLICK)
        f.back()
        assertTrue(f.skipped.isEmpty())
        assertTrue(f.done.isEmpty())
    }

    @Test
    fun nextIsNotOfferedDuringTheDemo() {
        val f = flow()
        f.completed(Challenge.MOVE)
        f.repeatDemo()
        assertFalse(f.canNext)
    }

    @Test
    fun theOptionalGestureCanBeSkippedLikeAnyOther() {
        val f = flow(start = Challenge.THREE_FINGERS)
        f.skip()
        assertEquals(Challenge.FOUR_FINGERS, f.challenge)
        assertEquals(setOf(Challenge.THREE_FINGERS), f.skipped)
    }

    @Test
    fun theShapeIsOnlyAGestureWhenShapesAreOn() {
        assertFalse(Challenge.SHAPE in flow().challenges)
        assertTrue(Challenge.SHAPE in PracticeFlow(Challenge.available(true)).challenges)
    }

    @Test
    fun aGestureThatIsNotInTheListIsIgnored() {
        val f = flow()
        f.completed(Challenge.SHAPE)
        assertFalse(Challenge.SHAPE in f.done)
        assertEquals(INTRO, f.phase)
    }
}
