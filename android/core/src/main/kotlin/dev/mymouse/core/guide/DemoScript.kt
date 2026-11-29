package dev.mymouse.core.guide

import dev.mymouse.core.gesture.TouchInput
import kotlin.math.cos
import kotlin.math.sin

/**
 * El guion fijo del modo demo (docs/spec-v7-guia.md §3.1): mover, clic, scroll, arrastrar, zoom y, si hay formas, dibujar una.
 * Son toques para el `TrackpadEngine`, no toques reales: así las capturas y el vídeo salen iguales cada vez. Es una función pura del
 * tamaño del área (sin azar ni reloj).
 */
object DemoScript {
    /** Un toque y el instante, en ms desde el inicio del guion, en que se inyecta. */
    data class Timed(val atMs: Long, val input: TouchInput)

    /** Pausa entre el final del guion y el principio de la vuelta siguiente. */
    const val LOOP_GAP_MS = 1_500L

    private const val FRAME_MS = 16L

    /** Duración del guion sin la pausa final (el último toque). */
    fun durationMs(script: List<Timed>): Long = script.maxOfOrNull { it.atMs } ?: 0L

    /** El guion para un área de [w]×[h] píxeles. [withShape]: añade al final el modo gestos con un círculo (4 dedos quietos y dibujar). */
    fun build(w: Float, h: Float, withShape: Boolean): List<Timed> {
        val out = ArrayList<Timed>()
        fun add(t: Long, input: TouchInput) { out += Timed(t, input) }

        /** Uno o más dedos que van de [from] a [to] en [durMs]; todos a la vez, cada uno con su id. */
        fun drag(t0: Long, durMs: Long, ids: List<Int>, from: List<Pair<Float, Float>>, to: List<Pair<Float, Float>>, stagger: Long = 10) {
            ids.forEachIndexed { i, id -> add(t0 + i * stagger, TouchInput.Down(id, from[i].first * w, from[i].second * h, t0 + i * stagger)) }
            val start = t0 + ids.size * stagger
            val frames = (durMs / FRAME_MS).toInt().coerceAtLeast(1)
            for (f in 1..frames) {
                val u = f / frames.toFloat()
                val t = start + f * FRAME_MS
                ids.forEachIndexed { i, id ->
                    val x = (from[i].first + (to[i].first - from[i].first) * u) * w
                    val y = (from[i].second + (to[i].second - from[i].second) * u) * h
                    add(t, TouchInput.Move(id, x, y, t, endOfSample = i == ids.lastIndex))
                }
            }
            val end = start + frames * FRAME_MS + 20
            ids.forEachIndexed { i, id -> add(end + i * 5, TouchInput.Up(id, to[i].first * w, to[i].second * h, end + i * 5)) }
        }

        fun tap(t0: Long, x: Float, y: Float) {
            add(t0, TouchInput.Down(0, x * w, y * h, t0))
            add(t0 + 60, TouchInput.Up(0, x * w, y * h, t0 + 60))
        }

        fun p(x: Float, y: Float) = x to y

        // 1. Mover el cursor.
        drag(500, 900, listOf(0), listOf(p(0.30f, 0.65f)), listOf(p(0.70f, 0.40f)))
        // 2. Clic.
        tap(2_000, 0.5f, 0.5f)
        // 3. Scroll con dos dedos (hacia arriba).
        drag(2_800, 900, listOf(0, 1), listOf(p(0.42f, 0.72f), p(0.58f, 0.72f)), listOf(p(0.42f, 0.30f), p(0.58f, 0.30f)))
        // 4. Arrastrar: toque, y enseguida otro toque que se mueve.
        tap(4_300, 0.3f, 0.5f)
        drag(4_480, 900, listOf(0), listOf(p(0.30f, 0.5f)), listOf(p(0.75f, 0.5f)))
        // 5. Zoom con dos dedos que se separan.
        drag(6_100, 900, listOf(0, 1), listOf(p(0.46f, 0.54f), p(0.54f, 0.46f)), listOf(p(0.28f, 0.72f), p(0.72f, 0.28f)))
        // 6. Una forma: cuatro dedos quietos, se levantan y un dedo dibuja un círculo.
        if (withShape) {
            val t0 = 7_600L
            val xs = listOf(0.2f, 0.4f, 0.6f, 0.8f)
            xs.forEachIndexed { i, x -> add(t0 + i * 20, TouchInput.Down(i, x * w, 0.7f * h, t0 + i * 20)) }
            val hold = t0 + 700
            xs.forEachIndexed { i, x -> add(hold + i * 5, TouchInput.Up(i, x * w, 0.7f * h, hold + i * 5)) }
            val start = hold + 400
            val n = 48
            for (k in 0..n) {
                val a = -Math.PI / 2 + 2 * Math.PI * k / n
                val x = (0.5f + 0.18f * cos(a).toFloat()) * w
                val y = (0.45f + 0.26f * sin(a).toFloat()) * h
                val t = start + 20 + k * 20L
                when (k) {
                    0 -> add(start, TouchInput.Down(0, x, y, start))
                    n -> add(t, TouchInput.Up(0, x, y, t))
                    else -> add(t, TouchInput.Move(0, x, y, t))
                }
            }
        }
        return out.sortedBy { it.atMs }
    }
}

/** Reproduce un guion: en cada llamada devuelve los toques que ya tocan. Al acabar espera [DemoScript.LOOP_GAP_MS] y empieza otra vez. */
class DemoPlayer(private val script: List<DemoScript.Timed>) {
    private var startMs = 0L
    private var next = 0
    private var started = false

    /** Vueltas completas hechas: la pantalla vuelve a empezar de cero cada vez que cambia. */
    var lap = 0
        private set
    private val length = DemoScript.durationMs(script) + DemoScript.LOOP_GAP_MS

    /** Los toques con su hora ya trasladada al reloj de [nowMs] (uptime), para pasarlos tal cual al motor. */
    fun poll(nowMs: Long): List<TouchInput> {
        if (script.isEmpty()) return emptyList()
        if (!started) {
            started = true
            startMs = nowMs
        }
        val out = ArrayList<TouchInput>()
        while (true) {
            if (next >= script.size) {
                if (nowMs - startMs < length) break
                startMs += length // otra vuelta
                next = 0
                lap++
            }
            val e = script[next]
            if (startMs + e.atMs > nowMs) break
            out += shifted(e.input, startMs)
            next++
        }
        return out
    }

    /** Cuándo toca el siguiente toque (para programar el reloj), o null si no hay guion. */
    fun nextAtMs(): Long? = script.getOrNull(next)?.let { startMs + it.atMs } ?: if (script.isEmpty()) null else startMs + length

    private fun shifted(i: TouchInput, base: Long): TouchInput = when (i) {
        is TouchInput.Down -> i.copy(timeMs = base + i.timeMs)
        is TouchInput.Move -> i.copy(timeMs = base + i.timeMs)
        is TouchInput.Up -> i.copy(timeMs = base + i.timeMs)
        is TouchInput.Cancel -> i.copy(timeMs = base + i.timeMs)
    }
}
