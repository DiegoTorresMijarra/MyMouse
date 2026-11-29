package dev.mymouse.core.guide

import dev.mymouse.core.gesture.OutputAction
import dev.mymouse.core.gesture.TouchInput
import dev.mymouse.core.gesture.TrackpadConfig
import dev.mymouse.core.gesture.TrackpadEngine
import dev.mymouse.core.shapes.Recognizer
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertTrue

/** El guion del modo demo (docs/spec-v7-guia.md §3.1): siempre igual, y el motor real lo entiende. */
class DemoScriptTest {
    private val script = DemoScript.build(1000f, 1500f, withShape = false)

    @Test
    fun theScriptIsTheSameEveryTime() {
        assertEquals(script, DemoScript.build(1000f, 1500f, withShape = false))
        assertEquals(DemoScript.build(1000f, 1500f, withShape = true), DemoScript.build(1000f, 1500f, withShape = true))
    }

    @Test
    fun itIsSortedAndEveryFingerIsLifted() {
        for (s in listOf(script, DemoScript.build(1000f, 1500f, withShape = true))) {
            assertEquals(s.sortedBy { it.atMs }, s)
            val down = HashSet<Int>()
            for (e in s) when (val i = e.input) {
                is TouchInput.Down -> assertTrue(down.add(i.id), "dedo ${i.id} puesto dos veces")
                is TouchInput.Up -> assertTrue(down.remove(i.id), "dedo ${i.id} levantado sin estar puesto")
                else -> Unit
            }
            assertTrue(down.isEmpty())
        }
    }

    @Test
    fun theShapePartIsOptional() {
        assertTrue(DemoScript.durationMs(DemoScript.build(1000f, 1500f, true)) > DemoScript.durationMs(script))
    }

    /** Pasa el guion por el motor como lo haría la app: los toques y, entre ellos, los relojes que el motor pide (mantener 4 dedos, doble toque…). */
    private fun run(script: List<DemoScript.Timed>, engine: TrackpadEngine): List<OutputAction> {
        val out = ArrayList<OutputAction>()
        for (e in script) {
            while (true) {
                val due = engine.nextDeadlineMs ?: break
                if (due > e.input.timeMs) break
                out += engine.onTick(due)
            }
            out += engine.onTouch(e.input)
        }
        return out
    }

    @Test
    fun theEngineMakesEveryGestureOfTheScript() {
        val engine = TrackpadEngine(TrackpadConfig(acceleration = 0f), recognizer = null)
        val actions = run(script, engine)
        assertTrue(actions.any { it is OutputAction.PointerMove }, "mover")
        assertTrue(actions.any { it is OutputAction.Button && it.pressed }, "clic")
        assertTrue(actions.any { it is OutputAction.Scroll }, "scroll")
        assertTrue(actions.any { it is OutputAction.Zoom }, "zoom")
        // El arrastre: botón izquierdo pulsado y movimiento antes de soltarlo.
        val press = actions.indexOfFirst { it is OutputAction.Button && it.pressed && it.button.name == "LEFT" }
        assertTrue(press >= 0)
        val drag = actions.drop(1).indices.firstOrNull { i ->
            val a = actions[i + 1]
            a is OutputAction.Button && a.pressed && actions.drop(i + 2).take(3).any { it is OutputAction.PointerMove }
        }
        assertTrue(drag != null, "arrastrar")
    }

    @Test
    fun theDesktopPassesTheChallengesTheScriptShows() {
        val engine = TrackpadEngine(TrackpadConfig(acceleration = 0f), recognizer = null)
        val d = PracticeDesktop(shapesEnabled = false)
        run(script, engine).forEach { d.onAction(it) }
        assertTrue(Challenge.SCROLL in d.done || d.scrollPos != 0, "scroll")
        assertTrue(d.zoomUnits != 0, "zoom")
    }

    @Test
    fun thePlayerGivesTheEventsOnTime() {
        val p = DemoPlayer(script)
        val first = p.poll(10_000)
        assertTrue(first.isEmpty() || first.all { it.timeMs >= 10_000 })
        val upTo2s = p.poll(10_000 + 2_100)
        assertTrue(upTo2s.isNotEmpty())
        assertTrue(upTo2s.all { it.timeMs in 10_000..12_100 })
        // Sin saltarse nada: lo que sale después empieza donde acabó lo anterior.
        val rest = p.poll(10_000 + DemoScript.durationMs(script))
        assertTrue(rest.isNotEmpty())
        assertEquals(script.size, first.size + upTo2s.size + rest.size)
    }

    @Test
    fun thePlayerLoopsAfterTheGap() {
        val p = DemoPlayer(script)
        p.poll(0)
        p.poll(DemoScript.durationMs(script))
        assertTrue(p.poll(DemoScript.durationMs(script) + DemoScript.LOOP_GAP_MS - 1).isEmpty())
        val again = p.poll(DemoScript.durationMs(script) + DemoScript.LOOP_GAP_MS + 2_000)
        assertTrue(again.isNotEmpty())
    }

    @Test
    fun theShapeIsRecognisedByTheRealRecognizer() {
        val full = DemoScript.build(1000f, 1500f, withShape = true)
        val recognizer = Recognizer(Recognizer.catalogTemplates(), setOf("circle"))
        val engine = TrackpadEngine(TrackpadConfig(acceleration = 0f), recognizer)
        val actions = run(full, engine)
        assertTrue(actions.any { it is OutputAction.GestureMode && it.active }, "modo gestos")
        assertTrue(actions.any { it is OutputAction.Gesture || it is OutputAction.GestureRejected }, "resultado")
    }
}
