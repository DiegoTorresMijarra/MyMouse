package dev.mymouse.core.guide

import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertTrue

/** Qué enseña el prompter del trackpad en cada fase de la práctica (v7.5). */
class PrompterTest {
    private fun steps(c: Challenge, vararg states: StepState) = PracticeStep.of(c).zip(states.toList()).map { StepProgress(it.first, it.second) }

    @Test
    fun theFirstIntroOnlyShowsTheSentence() {
        val c = Prompter.content(PracticePhase.INTRO, Challenge.MOVE, steps(Challenge.MOVE, StepState.CURRENT), firstTime = true, canNext = false)
        assertEquals(PrompterStatus.INTRO_FIRST, c.status)
        assertTrue(c.steps.isEmpty())
    }

    @Test
    fun laterIntrosShowTheStepsFromTheFirstOne() {
        val s = steps(Challenge.DRAG, StepState.CURRENT, StepState.PENDING)
        val c = Prompter.content(PracticePhase.INTRO, Challenge.DRAG, s, firstTime = false, canNext = false)
        assertEquals(PrompterStatus.INTRO, c.status)
        assertEquals(listOf(1, 2), c.steps.map { it.number })
        assertEquals(0, c.currentRow)
    }

    @Test
    fun theUsersTurnShowsTheCurrentStepAndTheNextOne() {
        val s = steps(Challenge.THREE_FINGERS, StepState.DONE, StepState.CURRENT, StepState.PENDING)
        val c = Prompter.content(PracticePhase.USER_TURN, Challenge.THREE_FINGERS, s, firstTime = false, canNext = false)
        assertEquals(PrompterStatus.USER_TURN, c.status)
        assertEquals(listOf(2, 3), c.steps.map { it.number })
        assertEquals(0, c.currentRow)
        assertTrue(c.showNote)
    }

    @Test
    fun theLastStepIsShownAloneWithoutANextOne() {
        val s = steps(Challenge.DRAG, StepState.DONE, StepState.CURRENT)
        val c = Prompter.content(PracticePhase.DEMO, Challenge.DRAG, s, firstTime = false, canNext = false)
        assertEquals(PrompterStatus.DEMO, c.status)
        assertEquals(listOf(2), c.steps.map { it.number })
    }

    @Test
    fun doneAndSkippedOnlyShowTheSentence() {
        val done = steps(Challenge.DRAG, StepState.DONE, StepState.DONE)
        assertEquals(PrompterStatus.DONE, Prompter.content(PracticePhase.DONE, Challenge.DRAG, done, false, canNext = true).status)
        val last = Prompter.content(PracticePhase.DONE, Challenge.DRAG, done, false, canNext = false)
        assertEquals(PrompterStatus.DONE_LAST, last.status)
        assertTrue(last.steps.isEmpty())
        val skipped = Prompter.content(PracticePhase.SKIPPED, Challenge.CLICK, steps(Challenge.CLICK, StepState.CURRENT, StepState.PENDING), false, false)
        assertEquals(PrompterStatus.SKIPPED, skipped.status)
        assertTrue(skipped.steps.isEmpty())
    }

    @Test
    fun aFinishedGestureReopenedShowsItsFirstStepsWithoutAHighlight() {
        val s = steps(Challenge.DRAG, StepState.DONE, StepState.DONE)
        val c = Prompter.content(PracticePhase.INTRO, Challenge.DRAG, s, firstTime = false, canNext = true)
        assertEquals(listOf(1, 2), c.steps.map { it.number })
        assertEquals(-1, c.currentRow)
    }

    @Test
    fun onlyTheThreeFingerChallengeCarriesTheNote() {
        val c = Prompter.content(PracticePhase.USER_TURN, Challenge.CLICK, steps(Challenge.CLICK, StepState.CURRENT, StepState.PENDING), false, false)
        assertFalse(c.showNote)
        val three = Prompter.content(PracticePhase.DEMO, Challenge.THREE_FINGERS, steps(Challenge.THREE_FINGERS, StepState.CURRENT, StepState.PENDING, StepState.PENDING), false, false)
        assertFalse(three.showNote) // durante la demo no estorba
    }
}
