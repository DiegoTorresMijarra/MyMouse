package dev.mymouse.core.guide

import dev.mymouse.core.gesture.TouchInput
import dev.mymouse.core.gesture.TrackpadConfig
import kotlin.math.cos
import kotlin.math.hypot
import kotlin.math.min
import kotlin.math.sin

/**
 * Las demos de la zona de práctica (docs/spec-v7-guia.md §2.8), una por gesto: el guion de toques que reproducen los dedos
 * fantasma sobre el trackpad. Son toques para el `TrackpadEngine`, no toques reales, así que salen iguales cada vez. Cada
 * demo es una función pura del tamaño del trackpad (sin azar ni reloj).
 *
 * Cada demo lleva su propia configuración del motor ([Demo.config]): sin aceleración y con una sensibilidad que depende del ancho
 * del trackpad, de modo que el mismo recorrido de dedos lleve el cursor al mismo sitio del escritorio simulado en cualquier móvil
 * y con cualquier ajuste del usuario.
 *
 * Los mismos trazos sirven de plantilla en el turno del usuario ([template]): dónde y cómo poner los dedos.
 */
object GestureDemos {
    /** Un toque y el instante, en ms desde el inicio de la demo, en que se inyecta. */
    data class Timed(val atMs: Long, val input: TouchInput)

    data class Pt(val x: Float, val y: Float)

    enum class Kind {
        /** Los dedos van de [Segment.from] a [Segment.to]. */
        STROKE,

        /** Toque rápido: los dedos tocan en [Segment.from] y se levantan. */
        TAP,

        /** Los dedos se apoyan quietos en [Segment.from] (la activación del modo gestos). */
        HOLD,
    }

    /**
     * Un trozo de la demo: lo que hacen uno o varios dedos mientras se explica [step]. [path] (si lo hay) es la trayectoria de
     * un solo dedo cuando no es una recta (la forma que se dibuja).
     */
    data class Segment(
        val step: PracticeStep,
        val kind: Kind,
        val startMs: Long,
        val endMs: Long,
        val from: List<Pt>,
        val to: List<Pt> = from,
        val path: List<Pt>? = null,
    )

    /** La demo de un gesto: toques, trozos, configuración del motor y dónde empieza el cursor del escritorio. */
    data class Demo(
        val challenge: Challenge,
        val events: List<Timed>,
        val segments: List<Segment>,
        val config: TrackpadConfig,
        val startCursor: Pt,
        /** true = el motor necesita el reconocedor de formas (el círculo del catálogo). */
        val needsRecognizer: Boolean,
        val durationMs: Long,
    )

    /** Pausa antes del primer toque (se ven los dedos aparecer) y tras el último (se ve el efecto). */
    const val LEAD_IN_MS = 400L
    const val TAIL_MS = 1_000L

    /** Desplazamiento horizontal del escritorio que cubre la mitad del ancho del trackpad (con [sensitivityFor]). */
    private const val DESKTOP_TRAVEL_PX = 2_140f

    private const val FRAME_MS = 16L

    /** Lo que se pierde al empezar a mover un dedo (el umbral de movimiento): se añade al recorrido para llegar justo. */
    private const val SLOP_PX = 10f

    /** Sensibilidad de los demos: medio ancho de trackpad = [DESKTOP_TRAVEL_PX] del escritorio. */
    fun sensitivityFor(width: Float): Float = DESKTOP_TRAVEL_PX / width

    /** Los trazos de un gesto para el turno del usuario: los mismos que la demo, sin el reloj. */
    fun template(c: Challenge, w: Float, h: Float): List<Segment> = build(c, w, h).segments

    /** La demo de [c] para un trackpad de [w]×[h] píxeles. */
    fun build(c: Challenge, w: Float, h: Float): Demo {
        val events = ArrayList<Timed>()
        val segments = ArrayList<Segment>()
        fun add(t: Long, input: TouchInput) { events += Timed(t, input) }

        val sens = sensitivityFor(w)
        val config = TrackpadConfig(
            acceleration = 0f,
            sensitivity = sens,
            naturalScroll = true,
            scrollInertia = false,
            windowsGestures = true,
            gestureFingers = 0,
            tapToDrag = true,
        )

        /** Píxeles del trackpad que llevan el cursor [dx],[dy] píxeles del escritorio, con el umbral de movimiento sumado. */
        fun padVector(dx: Float, dy: Float): Pt {
            val vx = dx / sens
            val vy = dy / sens
            val len = hypot(vx, vy)
            return if (len == 0f) Pt(0f, 0f) else Pt(vx + vx / len * SLOP_PX, vy + vy / len * SLOP_PX)
        }

        /** Varios dedos que van de [from] a [to] en [durMs], cada uno con su id. Devuelve cuándo se levanta el último. */
        fun stroke(step: PracticeStep, t0: Long, durMs: Long, ids: List<Int>, from: List<Pt>, to: List<Pt>, stagger: Long = 10): Long {
            ids.forEachIndexed { i, id -> add(t0 + i * stagger, TouchInput.Down(id, from[i].x, from[i].y, t0 + i * stagger)) }
            val start = t0 + ids.size * stagger
            val frames = (durMs / FRAME_MS).toInt().coerceAtLeast(1)
            for (f in 1..frames) {
                val u = f / frames.toFloat()
                val t = start + f * FRAME_MS
                ids.forEachIndexed { i, id ->
                    val x = from[i].x + (to[i].x - from[i].x) * u
                    val y = from[i].y + (to[i].y - from[i].y) * u
                    add(t, TouchInput.Move(id, x, y, t, endOfSample = i == ids.lastIndex))
                }
            }
            val end = start + frames * FRAME_MS + 20
            ids.forEachIndexed { i, id -> add(end + i * 5, TouchInput.Up(id, to[i].x, to[i].y, end + i * 5)) }
            val last = end + (ids.size - 1) * 5L
            segments += Segment(step, Kind.STROKE, t0, last, from, to)
            return last
        }

        /** Toque rápido de uno o más dedos. Devuelve cuándo se levanta el último. */
        fun tap(step: PracticeStep, t0: Long, pts: List<Pt>, holdMs: Long = 60, stagger: Long = 10): Long {
            pts.forEachIndexed { i, p -> add(t0 + i * stagger, TouchInput.Down(i, p.x, p.y, t0 + i * stagger)) }
            val up = t0 + holdMs + (pts.size - 1) * stagger
            pts.forEachIndexed { i, p -> add(up + i * 5, TouchInput.Up(i, p.x, p.y, up + i * 5)) }
            val last = up + (pts.size - 1) * 5L
            segments += Segment(step, Kind.TAP, t0, last, pts)
            return last
        }

        /** Un recorrido en pantalla, centrado en el trackpad, que mueve el cursor [dx],[dy] del escritorio. */
        fun centred(dx: Float, dy: Float): Pair<Pt, Pt> {
            val v = padVector(dx, dy)
            val from = Pt(w / 2 - v.x / 2, h / 2 - v.y / 2)
            return from to Pt(from.x + v.x, from.y + v.y)
        }

        val desktopCentre = Pt(PracticeDesktop.WINDOW_NOTES.centerX, PracticeDesktop.WINDOW_NOTES.centerY)
        var startCursor = desktopCentre
        var needsRecognizer = false
        var t = LEAD_IN_MS

        when (c) {
            Challenge.MOVE -> {
                val (a, b) = centred(PracticeDesktop.TARGET_X - startCursor.x, PracticeDesktop.TARGET_Y - startCursor.y)
                stroke(PracticeStep.MOVE_TO_TARGET, t, 1_100, listOf(0), listOf(a), listOf(b))
            }

            Challenge.CLICK -> {
                val b = PracticeDesktop.BUTTON
                val (from, to) = centred(b.centerX - startCursor.x, b.centerY - startCursor.y)
                t = stroke(PracticeStep.CLICK_AIM, t, 1_000, listOf(0), listOf(from), listOf(to)) + 450
                tap(PracticeStep.CLICK_TAP, t, listOf(to))
            }

            Challenge.RIGHT_CLICK -> {
                startCursor = Pt(1_300f, 760f) // fuera de las dos ventanas
                val n = PracticeDesktop.WINDOW_NOTES
                val (from, to) = centred(n.centerX - startCursor.x, n.centerY - startCursor.y)
                t = stroke(PracticeStep.RIGHT_AIM, t, 1_000, listOf(0), listOf(from), listOf(to)) + 450
                val gap = 0.04f * w
                tap(PracticeStep.RIGHT_TAP, t, listOf(Pt(to.x - gap, to.y), Pt(to.x + gap, to.y)), holdMs = 70)
            }

            Challenge.SCROLL -> {
                // Dos pasadas hacia arriba; la velocidad del scroll se ajusta para que entre las dos lleguen al final del texto.
                val travel = 0.52f * h
                val gap = 0.08f * w
                val units = PracticeDesktop.SCROLL_LENGTH * 1.05f
                val demoConfig = config.copy(scrollSpeed = units / 2f / (travel - 8f))
                val from = listOf(Pt(w / 2 - gap, 0.78f * h), Pt(w / 2 + gap, 0.78f * h))
                val to = listOf(Pt(w / 2 - gap, 0.78f * h - travel), Pt(w / 2 + gap, 0.78f * h - travel))
                t = stroke(PracticeStep.SCROLL_DOWN, t, 700, listOf(0, 1), from, to) + 350
                stroke(PracticeStep.SCROLL_DOWN, t, 700, listOf(0, 1), from, to)
                return finish(c, events, segments, demoConfig, startCursor, false)
            }

            Challenge.DRAG -> {
                val icon = PracticeDesktop.ICON
                val folder = PracticeDesktop.FOLDER
                val (from, to) = centred(icon.centerX - startCursor.x, icon.centerY - startCursor.y)
                // Cruzar el escritorio entero no cabe en el trackpad: el arrastre va desde el icono al centro de la carpeta.
                val drop = padVector(folder.centerX - icon.centerX, folder.centerY - icon.centerY)
                t = stroke(PracticeStep.DRAG_GRAB, t, 900, listOf(0), listOf(from), listOf(to)) + 300
                t = tap(PracticeStep.DRAG_GRAB, t, listOf(to)) + 120 // el segundo toque llega antes de que acabe el doble toque (250 ms)
                val end = Pt(to.x + drop.x, to.y + drop.y)
                stroke(PracticeStep.DRAG_DROP, t, 900, listOf(0), listOf(to), listOf(end))
            }

            Challenge.ZOOM -> {
                fun p(x: Float, y: Float) = Pt(x * w, y * h)
                stroke(
                    PracticeStep.ZOOM_PINCH, t, 1_000, listOf(0, 1),
                    listOf(p(0.46f, 0.54f), p(0.54f, 0.46f)), listOf(p(0.28f, 0.72f), p(0.72f, 0.28f)),
                )
            }

            Challenge.THREE_FINGERS -> {
                val xs = listOf(0.35f, 0.5f, 0.65f)
                fun col(y: Float) = xs.map { Pt(it * w, y * h) }
                t = stroke(PracticeStep.THREE_UP, t, 800, listOf(0, 1, 2), col(0.72f), col(0.28f)) + 450
                t = stroke(PracticeStep.THREE_DOWN, t, 800, listOf(0, 1, 2), col(0.28f), col(0.72f)) + 450
                stroke(
                    PracticeStep.THREE_SIDE, t, 800, listOf(0, 1, 2),
                    xs.map { Pt((it - 0.2f) * w, 0.5f * h) }, xs.map { Pt((it + 0.2f) * w, 0.5f * h) },
                )
            }

            Challenge.FOUR_FINGERS -> {
                val pts = listOf(0.2f, 0.4f, 0.6f, 0.8f).map { Pt(it * w, 0.55f * h) }
                // Un doble toque abre el teclado y otro lo cierra; entre los dos toques de la pareja pasa menos de 350 ms.
                t = tap(PracticeStep.FOUR_OPEN, t, pts, holdMs = 100, stagger = 20)
                t = tap(PracticeStep.FOUR_OPEN, t + 200, pts, holdMs = 100, stagger = 20) + 1_300
                t = tap(PracticeStep.FOUR_CLOSE, t, pts, holdMs = 100, stagger = 20)
                tap(PracticeStep.FOUR_CLOSE, t + 200, pts, holdMs = 100, stagger = 20)
            }

            Challenge.SHAPE -> {
                needsRecognizer = true
                // Cuatro dedos quietos activan el modo gestos; se levantan y un dedo dibuja un círculo.
                val pts = listOf(0.2f, 0.4f, 0.6f, 0.8f).map { Pt(it * w, 0.75f * h) }
                val holdAt = t
                pts.forEachIndexed { i, p -> add(holdAt + i * 20, TouchInput.Down(i, p.x, p.y, holdAt + i * 20)) }
                val release = holdAt + 700
                pts.forEachIndexed { i, p -> add(release + i * 5, TouchInput.Up(i, p.x, p.y, release + i * 5)) }
                segments += Segment(PracticeStep.SHAPE_DRAW, Kind.HOLD, holdAt, release + 15, pts)

                val start = release + 450
                val r = 0.27f * min(w, h)
                val n = 48
                val circle = ArrayList<Pt>()
                for (k in 0..n) {
                    val a = -Math.PI / 2 + 2 * Math.PI * k / n
                    circle += Pt(w / 2 + r * cos(a).toFloat(), 0.4f * h + r * sin(a).toFloat())
                }
                circle.forEachIndexed { k, p ->
                    val at = start + 20 + k * 20L
                    when (k) {
                        0 -> add(start, TouchInput.Down(0, p.x, p.y, start))
                        n -> add(at, TouchInput.Up(0, p.x, p.y, at))
                        else -> add(at, TouchInput.Move(0, p.x, p.y, at))
                    }
                }
                segments += Segment(PracticeStep.SHAPE_DRAW, Kind.STROKE, start, start + 20 + n * 20L, listOf(circle.first()), listOf(circle.last()), circle)
                return finish(c, events, segments, config.copy(gestureFingers = 4), startCursor, needsRecognizer)
            }
        }
        return finish(c, events, segments, config, startCursor, needsRecognizer)
    }

    private fun finish(
        c: Challenge, events: List<Timed>, segments: List<Segment>, config: TrackpadConfig, startCursor: Pt, needsRecognizer: Boolean,
    ): Demo {
        val sorted = events.sortedBy { it.atMs }
        val last = sorted.maxOfOrNull { it.atMs } ?: 0L
        return Demo(c, sorted, segments.sortedBy { it.startMs }, config, startCursor, needsRecognizer, last + TAIL_MS)
    }
}
