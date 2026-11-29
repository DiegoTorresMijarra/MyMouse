package dev.mymouse.core.guide

import dev.mymouse.core.gesture.OutputAction
import dev.mymouse.core.gesture.TouchInput.Cancel
import dev.mymouse.core.gesture.TouchInput.Down
import dev.mymouse.core.gesture.TouchInput.Move
import dev.mymouse.core.gesture.TouchInput.Up
import dev.mymouse.core.shapes.RejectReason
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertNull
import kotlin.test.assertTrue

/** Los consejos al vuelo (docs/spec-v7-guia.md §2.7). 10 px por milímetro, pantalla de 700×1400 px (70×140 mm). */
class TipDetectorTest {
    private val d = TipDetector(pxPerMm = 10f, widthPx = 700f, heightPx = 1400f)

    private fun mm(value: Float) = value * 10f

    @Test
    fun twoFingersTooCloseTogetherSuggestSeparatingThem() {
        assertNull(d.onTouch(Down(0, 300f, 600f, 0)))
        assertEquals(Tip.CLOSE_FINGERS, d.onTouch(Down(1, 300f + mm(8f), 600f, 10)))
    }

    @Test
    fun twoFingersWellSeparatedAreFine() {
        d.onTouch(Down(0, 300f, 600f, 0))
        assertNull(d.onTouch(Down(1, 300f + mm(20f), 600f, 10)))
    }

    @Test
    fun threeCloseFingersAreNotTheTwoFingerTip() {
        d.onTouch(Down(0, 300f, 600f, 0))
        d.onTouch(Down(1, 300f + mm(20f), 600f, 5))
        assertNull(d.onTouch(Down(2, 300f + mm(8f), 600f, 10)))
    }

    @Test
    fun aTwoFingerGestureThatTurnsIntoOneFingerSuggestsSeparatingThem() {
        d.onTouch(Down(0, 300f, 600f, 0))
        d.onTouch(Down(1, 300f + mm(15f), 600f, 5))
        d.onTouch(Move(0, 300f, 640f, 40, endOfSample = false))
        d.onTouch(Move(1, 300f + mm(15f), 640f, 40))
        d.onTouch(Move(0, 300f, 700f, 80, endOfSample = false))
        d.onTouch(Move(1, 300f + mm(15f), 700f, 80))
        assertNull(d.onTouch(Up(1, 300f + mm(15f), 700f, 90))) // uno desaparece...
        assertEquals(Tip.CLOSE_FINGERS, d.onTouch(Move(0, 300f, 900f, 120))) // ...y el otro sigue moviéndose
    }

    @Test
    fun liftingTwoFingersOneAfterTheOtherIsNotATip() {
        d.onTouch(Down(0, 300f, 600f, 0))
        d.onTouch(Down(1, 300f + mm(30f), 600f, 5))
        d.onTouch(Move(0, 300f, 700f, 40, endOfSample = false))
        d.onTouch(Move(1, 300f + mm(30f), 700f, 40))
        assertNull(d.onTouch(Up(1, 300f + mm(30f), 700f, 90)))
        assertNull(d.onTouch(Move(0, 300f, 900f, 120))) // estaban separados: no se habían fusionado
        assertNull(d.onTouch(Up(0, 300f, 900f, 130)))
    }

    @Test
    fun touchesOnTheEdgeDuringAGestureSuggestNotRestingThePalm() {
        d.onTouch(Down(0, 300f, 600f, 0))
        assertNull(d.onTouch(Down(1, 5f, 600f, 10))) // el primero del borde no basta
        d.onTouch(Up(1, 5f, 600f, 20))
        assertEquals(Tip.PALM_EDGE, d.onTouch(Down(2, 695f, 900f, 30)))
    }

    @Test
    fun anEdgeTouchOnItsOwnIsNotAGesture() {
        repeat(5) {
            assertNull(d.onTouch(Down(0, 5f, 600f, it * 100L)))
            d.onTouch(Up(0, 5f, 600f, it * 100L + 50))
        }
    }

    @Test
    fun threeFailedShapesSuggestThePractice() {
        repeat(2) { assertNull(d.onOutput(OutputAction.GestureRejected(RejectReason.NOT_RECOGNIZED))) }
        assertEquals(Tip.TRY_PRACTICE, d.onOutput(OutputAction.GestureRejected(RejectReason.TIMEOUT)))
    }

    @Test
    fun aRecognisedShapeBreaksTheStreak() {
        repeat(2) { d.onOutput(OutputAction.GestureRejected(RejectReason.NOT_RECOGNIZED)) }
        d.onOutput(OutputAction.Gesture("circle", 0.9f))
        repeat(2) { assertNull(d.onOutput(OutputAction.GestureRejected(RejectReason.NOT_RECOGNIZED))) }
    }

    @Test
    fun theThirdScrollThatTurnsIntoAPinchGivesTheTip() {
        var tip: Tip? = null
        repeat(3) {
            d.onTouch(Down(0, 300f, 600f, 0))
            d.onOutput(OutputAction.Scroll(-10, 0))
            tip = d.onOutput(OutputAction.Zoom(30))
            d.onTouch(Up(0, 300f, 600f, 100))
        }
        assertEquals(Tip.SCROLL_TOGETHER, tip)
    }

    @Test
    fun withinOneTouchTheScrollToPinchCountsOnce() {
        d.onTouch(Down(0, 300f, 600f, 0))
        d.onOutput(OutputAction.Scroll(-10, 0))
        repeat(10) { assertNull(d.onOutput(OutputAction.Zoom(30))) }
    }

    @Test
    fun aPinchWithoutScrollIsNotATip() {
        repeat(5) {
            d.onTouch(Down(0, 300f, 600f, 0))
            assertNull(d.onOutput(OutputAction.Zoom(30)))
            d.onTouch(Up(0, 300f, 600f, 100))
        }
    }

    @Test
    fun cancelForgetsTheFingers() {
        d.onTouch(Down(0, 300f, 600f, 0))
        d.onTouch(Cancel(10))
        assertNull(d.onTouch(Down(1, 300f + mm(8f), 600f, 20))) // ya no hay otro dedo cerca
    }

    // ---- Una sola vez ----

    @Test
    fun eachTipIsShownOnlyOnce() {
        val center = TipCenter()
        assertEquals(Tip.CLOSE_FINGERS, center.offer(Tip.CLOSE_FINGERS))
        assertNull(center.offer(Tip.CLOSE_FINGERS))
        assertEquals(Tip.PALM_EDGE, center.offer(Tip.PALM_EDGE))
    }

    @Test
    fun tipsCanBeTurnedOff() {
        val center = TipCenter(enabled = false)
        assertNull(center.offer(Tip.CLOSE_FINGERS))
        assertTrue(center.shown.isEmpty())
        center.enabled = true
        assertEquals(Tip.CLOSE_FINGERS, center.offer(Tip.CLOSE_FINGERS)) // al apagarlos no se gastó
    }

    @Test
    fun alreadyShownTipsStayShownAcrossSessions() {
        val saved = Tip.format(TipCenter().also { it.offer(Tip.PALM_EDGE) }.shown)
        assertNull(TipCenter(Tip.parse(saved)).offer(Tip.PALM_EDGE))
    }

    @Test
    fun thePracticeTipIsNotShownInsideThePractice() {
        assertNull(TipCenter().offer(Tip.TRY_PRACTICE, inPractice = true))
        assertEquals(Tip.TRY_PRACTICE, TipCenter().offer(Tip.TRY_PRACTICE))
    }

    @Test
    fun thePointerPrecisionTipIsNeverDetected() {
        assertNull(TipCenter().offer(Tip.POINTER_PRECISION))
    }
}
