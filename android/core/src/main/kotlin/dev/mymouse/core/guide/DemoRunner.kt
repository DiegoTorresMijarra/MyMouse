package dev.mymouse.core.guide

import dev.mymouse.core.gesture.TouchInput
import dev.mymouse.core.gesture.TrackpadEngine
import dev.mymouse.core.shapes.Recognizer

/**
 * Reproduce una [GestureDemos.Demo] (docs/spec-v7-guia.md §2.8): pasa sus toques por un `TrackpadEngine` propio, con la
 * configuración de la demo, y aplica lo que decide a un [PracticeDesktop] propio. Así la demo no toca el escritorio ni el motor
 * del usuario, y sale igual con cualquier ajuste suyo. La app solo dibuja [desktop], los dedos fantasma ([ghosts]) y los pasos.
 *
 * El reloj es el de la demo: [advance] recibe los ms transcurridos desde que empezó.
 */
class DemoRunner(val demo: GestureDemos.Demo) {
    val desktop = PracticeDesktop(shapesEnabled = true).also { it.placeCursor(demo.startCursor.x, demo.startCursor.y) }
    private val engine = TrackpadEngine(
        demo.config,
        if (demo.needsRecognizer) Recognizer(Recognizer.catalogTemplates(), setOf("circle")) else null,
    )
    private var next = 0
    private val fingers = LinkedHashMap<Int, GestureDemos.Pt>()

    /** Los dedos que están puestos ahora (id → posición en píxeles del trackpad). */
    val ghosts: Map<Int, GestureDemos.Pt> get() = fingers

    var elapsedMs = 0L
        private set

    /** La demo ha llegado a su fin: todos los toques dados y pasado el último instante. */
    val finished: Boolean get() = next >= demo.events.size && elapsedMs >= demo.durationMs

    /** Avanza la demo hasta [toMs] (ms desde el inicio) y devuelve true si algo ha cambiado (para redibujar). */
    fun advance(toMs: Long): Boolean {
        if (toMs <= elapsedMs && next > 0) return false
        elapsedMs = maxOf(elapsedMs, toMs)
        var changed = false
        var guard = 0
        while (guard++ < MAX_STEPS) {
            val event = demo.events.getOrNull(next)
            val due = engine.nextDeadlineMs
            if (due != null && due <= elapsedMs && (event == null || due <= event.atMs)) {
                apply(engine.onTick(due))
                changed = true
                continue
            }
            if (event != null && event.atMs <= elapsedMs) {
                track(event.input)
                apply(engine.onTouch(event.input))
                next++
                changed = true
                continue
            }
            break
        }
        return changed
    }

    private fun apply(actions: List<dev.mymouse.core.gesture.OutputAction>) {
        for (a in actions) desktop.onAction(a)
    }

    private fun track(input: TouchInput) {
        when (input) {
            is TouchInput.Down -> fingers[input.id] = GestureDemos.Pt(input.x, input.y)
            is TouchInput.Move -> if (input.id in fingers) fingers[input.id] = GestureDemos.Pt(input.x, input.y)
            is TouchInput.Up -> fingers.remove(input.id)
            is TouchInput.Cancel -> fingers.clear()
        }
    }

    /** El paso que se está explicando ahora: el del último trozo que ha empezado (el primero, antes de que empiece ninguno). */
    fun currentStep(): PracticeStep? {
        val started = demo.segments.lastOrNull { it.startMs <= elapsedMs }
        return (started ?: demo.segments.firstOrNull())?.step
    }

    /** Los pasos del gesto con su estado a lo largo de la demo: los anteriores al actual, hechos; al acabar, todos. */
    fun steps(): List<StepProgress> {
        val steps = PracticeStep.of(demo.challenge)
        val current = steps.indexOf(currentStep())
        return steps.mapIndexed { i, step ->
            StepProgress(step, if (finished || i < current) StepState.DONE else if (i == current) StepState.CURRENT else StepState.PENDING)
        }
    }

    private companion object {
        const val MAX_STEPS = 100_000
    }
}
