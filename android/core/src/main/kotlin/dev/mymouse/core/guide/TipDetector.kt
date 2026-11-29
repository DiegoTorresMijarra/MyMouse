package dev.mymouse.core.guide

import dev.mymouse.core.gesture.OutputAction
import dev.mymouse.core.gesture.TouchInput
import kotlin.math.hypot

/**
 * Detecta los problemas habituales al tocar (docs/spec-v7-guia.md §2.7). Se alimenta con lo mismo que el `TrackpadEngine`: los toques
 * que entran y las acciones que salen. Devuelve el consejo en cuanto se da la causa; que se muestre una sola vez lo decide [TipCenter].
 * Los umbrales van en milímetros y se convierten con [pxPerMm] (la densidad física de la pantalla).
 */
class TipDetector(private val pxPerMm: Float, private val widthPx: Float, private val heightPx: Float) {
    private val fingers = HashMap<Int, Pair<Float, Float>>()

    private var edgeHits = 0
    private var failures = 0
    private var scrollToPinch = 0

    // Dos dedos que pasan a uno a mitad del gesto.
    private var twoFingersStart: Pair<Float, Float>? = null
    private var twoFingersMoved = false
    private var lastPairDistancePx = Float.MAX_VALUE
    private var mergedAt: Pair<Float, Float>? = null

    // Dentro de un mismo toque (hasta que se levantan todos los dedos).
    private var scrolledInSequence = false
    private var countedInSequence = false

    fun onTouch(e: TouchInput): Tip? {
        var tip: Tip? = null
        when (e) {
            is TouchInput.Down -> {
                val others = fingers.values.toList()
                if (others.isNotEmpty() && isEdge(e.x, e.y)) {
                    edgeHits++
                    if (edgeHits >= EDGE_HITS) {
                        edgeHits = 0
                        tip = Tip.PALM_EDGE
                    }
                }
                fingers[e.id] = e.x to e.y
                mergedAt = null
                if (fingers.size == 2) {
                    val (a, b) = fingers.values.toList()
                    lastPairDistancePx = hypot(a.first - b.first, a.second - b.second)
                    twoFingersStart = center()
                    twoFingersMoved = false
                    if (lastPairDistancePx < CLOSE_MM * pxPerMm && tip == null) tip = Tip.CLOSE_FINGERS
                }
            }

            is TouchInput.Move -> {
                if (e.id in fingers) fingers[e.id] = e.x to e.y
                if (fingers.size == 2) {
                    val (a, b) = fingers.values.toList()
                    lastPairDistancePx = hypot(a.first - b.first, a.second - b.second)
                    val start = twoFingersStart
                    val c = center()
                    if (start != null && hypot(c.first - start.first, c.second - start.second) > MOVED_MM * pxPerMm) twoFingersMoved = true
                }
                val merged = mergedAt
                if (merged != null && fingers.size == 1) {
                    val p = fingers.values.first()
                    if (hypot(p.first - merged.first, p.second - merged.second) > KEEP_MOVING_MM * pxPerMm) {
                        mergedAt = null
                        tip = Tip.CLOSE_FINGERS
                    }
                }
            }

            is TouchInput.Up -> {
                val wasTwo = fingers.size == 2
                fingers.remove(e.id)
                if (wasTwo && twoFingersMoved && lastPairDistancePx < MERGE_MM * pxPerMm) mergedAt = fingers.values.firstOrNull()
                else if (fingers.size != 1) mergedAt = null
            }

            is TouchInput.Cancel -> {
                fingers.clear()
                mergedAt = null
            }
        }
        if (fingers.isEmpty()) {
            mergedAt = null
            scrolledInSequence = false
            countedInSequence = false
        }
        return tip
    }

    fun onOutput(a: OutputAction): Tip? {
        when (a) {
            is OutputAction.Scroll -> scrolledInSequence = true
            is OutputAction.Zoom -> if (scrolledInSequence && !countedInSequence) {
                countedInSequence = true
                if (++scrollToPinch >= SCROLL_TO_PINCH) {
                    scrollToPinch = 0
                    return Tip.SCROLL_TOGETHER
                }
            }

            is OutputAction.Gesture -> failures = 0
            is OutputAction.GestureRejected -> if (++failures >= FAILURES) {
                failures = 0
                return Tip.TRY_PRACTICE
            }

            else -> Unit
        }
        return null
    }

    private fun isEdge(x: Float, y: Float): Boolean {
        val m = EDGE_MM * pxPerMm
        return x < m || x > widthPx - m || y > heightPx - m
    }

    private fun center(): Pair<Float, Float> =
        fingers.values.let { f -> f.sumOf { it.first.toDouble() }.toFloat() / f.size to f.sumOf { it.second.toDouble() }.toFloat() / f.size }

    companion object {
        /** Dos dedos más cerca que esto pueden verse como uno (docs/spec-v7-guia.md §2.7: ajustar probando). */
        const val CLOSE_MM = 12f

        /** Dos dedos que se fusionan: su última distancia antes de desaparecer uno. */
        const val MERGE_MM = 25f

        /** Recorrido del centro de 2 dedos para decir que había un gesto en marcha. */
        const val MOVED_MM = 4f

        /** Lo que debe seguir moviéndose el dedo que queda para que se tome por un gesto de 2 dedos cortado. */
        const val KEEP_MOVING_MM = 8f

        /** Franja del borde donde un toque suele ser la palma. */
        const val EDGE_MM = 4f
        const val EDGE_HITS = 2
        const val FAILURES = 3
        const val SCROLL_TO_PINCH = 3
    }
}

/** Qué consejos ya se han mostrado y si se muestran: cada uno sale como mucho una vez. */
class TipCenter(shown: Set<Tip> = emptySet(), var enabled: Boolean = true) {
    private val _shown = shown.toMutableSet()
    val shown: Set<Tip> get() = _shown

    /** Devuelve el consejo si hay que mostrarlo ahora (y lo da por mostrado), o null. [inPractice]: ya está en la práctica. */
    fun offer(tip: Tip?, inPractice: Boolean = false): Tip? {
        if (tip == null || !enabled || !tip.detectable || tip in _shown) return null
        if (tip == Tip.TRY_PRACTICE && inPractice) return null
        _shown += tip
        return tip
    }
}
