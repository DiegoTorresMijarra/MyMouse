package dev.mymouse.core.guide

import dev.mymouse.core.gesture.TouchInput
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertTrue

/** Las demos por gesto (docs/spec-v7-guia.md §2.8): siempre iguales, caben en el trackpad y el motor real las entiende. */
class GestureDemosTest {
    /** Trackpads de formas distintas: vertical, horizontal en un móvil y horizontal bajo. */
    private val sizes = listOf(1000f to 1500f, 900f to 500f, 1100f to 420f, 600f to 800f)

    private fun everyDemo(check: (Challenge, Float, Float, GestureDemos.Demo) -> Unit) {
        for ((w, h) in sizes) for (c in Challenge.entries) check(c, w, h, GestureDemos.build(c, w, h))
    }

    /** Pasa la demo entera por el [DemoRunner] a ritmo de pantalla (8 ms) y devuelve el runner. */
    private fun play(demo: GestureDemos.Demo): DemoRunner {
        val runner = DemoRunner(demo)
        var t = 0L
        while (!runner.finished && t < demo.durationMs + 5_000) {
            runner.advance(t)
            t += 8
        }
        return runner
    }

    @Test
    fun aDemoIsTheSameEveryTime() {
        everyDemo { c, w, h, demo -> assertEquals(demo, GestureDemos.build(c, w, h), c.name) }
    }

    @Test
    fun itIsSortedAndEveryFingerIsLifted() {
        everyDemo { c, _, _, demo ->
            assertEquals(demo.events.sortedBy { it.atMs }, demo.events, c.name)
            val down = HashSet<Int>()
            for (e in demo.events) when (val i = e.input) {
                is TouchInput.Down -> assertTrue(down.add(i.id), "$c: dedo ${i.id} puesto dos veces")
                is TouchInput.Up -> assertTrue(down.remove(i.id), "$c: dedo ${i.id} levantado sin estar puesto")
                else -> Unit
            }
            assertTrue(down.isEmpty(), c.name)
            assertTrue(demo.durationMs > demo.events.last().atMs, c.name)
        }
    }

    @Test
    fun theFingersNeverLeaveTheTrackpad() {
        everyDemo { c, w, h, demo ->
            for (e in demo.events) {
                val (x, y) = when (val i = e.input) {
                    is TouchInput.Down -> i.x to i.y
                    is TouchInput.Move -> i.x to i.y
                    is TouchInput.Up -> i.x to i.y
                    is TouchInput.Cancel -> continue
                }
                assertTrue(x in 0f..w && y in 0f..h, "$c ${w}x$h: ($x, $y) fuera del trackpad")
            }
        }
    }

    @Test
    fun theEngineAndTheDesktopPassEveryChallengeTheDemoShows() {
        everyDemo { c, w, h, demo ->
            val runner = play(demo)
            assertTrue(runner.finished, "$c ${w}x$h no acaba")
            assertTrue(c in runner.desktop.done, "$c ${w}x$h: la demo no supera el reto")
        }
    }

    @Test
    fun aBigJumpOfTheClockGivesTheSameResultAsSmallSteps() {
        // La app se pausa un momento y al volver el reloj salta: la demo acaba igual.
        for (c in Challenge.entries) {
            val demo = GestureDemos.build(c, 1000f, 1500f)
            val runner = DemoRunner(demo)
            runner.advance(demo.durationMs)
            assertTrue(c in runner.desktop.done, c.name)
        }
    }

    @Test
    fun fingersAreShownWhileTheyAreDownAndGoAtTheEnd() {
        for (c in Challenge.entries) {
            val demo = GestureDemos.build(c, 1000f, 1500f)
            val runner = DemoRunner(demo)
            runner.advance(0)
            assertTrue(runner.ghosts.isEmpty(), "$c: dedos antes de empezar")
            val seen = (0L..demo.durationMs step 8).any { t -> runner.advance(t); runner.ghosts.isNotEmpty() }
            assertTrue(seen, c.name)
            runner.advance(demo.durationMs)
            assertTrue(runner.ghosts.isEmpty(), "$c: dedos al acabar")
        }
    }

    @Test
    fun theSegmentsExplainEveryStepOfTheChallengeInOrder() {
        everyDemo { c, _, _, demo ->
            assertEquals(PracticeStep.of(c), demo.segments.map { it.step }.distinct(), c.name)
            assertTrue(demo.segments.all { it.startMs in 1..demo.durationMs && it.endMs >= it.startMs }, c.name)
        }
    }

    @Test
    fun theStepsAdvanceWithTheDemoAndAreAllDoneAtTheEnd() {
        val demo = GestureDemos.build(Challenge.DRAG, 1000f, 1500f)
        val runner = DemoRunner(demo)
        runner.advance(0)
        assertEquals(listOf(StepState.CURRENT, StepState.PENDING), runner.steps().map { it.state })
        val drop = demo.segments.first { it.step == PracticeStep.DRAG_DROP }
        runner.advance(drop.startMs + 10)
        assertEquals(listOf(StepState.DONE, StepState.CURRENT), runner.steps().map { it.state })
        runner.advance(demo.durationMs)
        assertEquals(listOf(StepState.DONE, StepState.DONE), runner.steps().map { it.state })
    }

    @Test
    fun threeFingerStepsFollowTheThreeSwipes() {
        val demo = GestureDemos.build(Challenge.THREE_FINGERS, 1000f, 1500f)
        val runner = DemoRunner(demo)
        for (step in PracticeStep.of(Challenge.THREE_FINGERS)) {
            val seg = demo.segments.first { it.step == step }
            runner.advance(seg.startMs + 5)
            assertEquals(step, runner.currentStep())
        }
    }

    @Test
    fun theDragDemoGrabsTheIconAndDropsItInTheFolder() {
        val runner = DemoRunner(GestureDemos.build(Challenge.DRAG, 1000f, 1500f))
        val demo = runner.demo
        val grab = demo.segments.last { it.step == PracticeStep.DRAG_GRAB }
        runner.advance(grab.endMs + 40)
        assertTrue(runner.desktop.dragging, "el icono se coge")
        runner.advance(demo.durationMs)
        assertEquals(PracticeDesktop.Event.DROPPED, runner.desktop.lastEvent)
    }

    @Test
    fun theShapeDemoDrawsACircleTheRealRecognizerAccepts() {
        everyDemo { c, w, h, demo ->
            if (c != Challenge.SHAPE) return@everyDemo
            assertTrue(demo.needsRecognizer)
            assertEquals(PracticeDesktop.Event.SHAPE, play(demo).desktop.lastEvent, "${w}x$h")
        }
    }

    @Test
    fun theTemplateIsTheDemoWithoutTheClock() {
        for (c in Challenge.entries) {
            assertEquals(GestureDemos.build(c, 800f, 600f).segments, GestureDemos.template(c, 800f, 600f), c.name)
        }
    }

    @Test
    fun theDemoCursorStartsWhereItIsMeantTo() {
        val d = DemoRunner(GestureDemos.build(Challenge.RIGHT_CLICK, 1000f, 1500f)).desktop
        assertEquals(1_300f, d.cursorX)
        assertEquals(760f, d.cursorY)
    }
}
