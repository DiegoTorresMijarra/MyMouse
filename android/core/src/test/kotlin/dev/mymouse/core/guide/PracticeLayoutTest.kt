package dev.mymouse.core.guide

import dev.mymouse.core.gesture.OutputAction.Button
import dev.mymouse.core.gesture.OutputAction.PointerMove
import dev.mymouse.core.protocol.MouseButton.LEFT
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertTrue

/** El reparto de alturas y el resalte de los elementos activos de la práctica (v7.7). */
class PracticeLayoutTest {
    private val frame = PracticeLayout.FRAME_DP

    @Test
    fun `el escritorio mide lo que pide su aspecto y el trackpad se queda el resto`() {
        // 412 x 915: el escritorio es 16:9 al ancho de la tarjeta (380 dp) y el trackpad tiene el resto.
        val h = PracticeLayout.desktopHeight(total = 800f, width = 380f, gap = 8f, frame = frame, minDesktop = 140f, minPad = 240f)
        assertEquals(PracticeLayout.heightForWidth(380f, frame), h, 0.01f)
        assertTrue(800f - 8f - h > 800f / 2, "el trackpad es mayor que la mitad")
    }

    @Test
    fun `en un movil bajo el trackpad conserva su minimo`() {
        val h = PracticeLayout.desktopHeight(total = 400f, width = 380f, gap = 8f, frame = frame, minDesktop = 140f, minPad = 240f)
        assertEquals(400f - 8f - 240f, h, 0.01f)
    }

    @Test
    fun `el escritorio nunca baja de su minimo ni se sale del total`() {
        val h = PracticeLayout.desktopHeight(total = 300f, width = 380f, gap = 8f, frame = frame, minDesktop = 140f, minPad = 240f)
        assertEquals(140f, h, 0.01f)
        val tiny = PracticeLayout.desktopHeight(total = 100f, width = 380f, gap = 8f, frame = frame, minDesktop = 140f, minPad = 240f)
        assertEquals(92f, tiny, 0.01f)
    }

    @Test
    fun `en horizontal el escritorio toma el ancho que le pide su aspecto a la altura`() {
        val w = PracticeLayout.desktopWidth(total = 880f, height = 200f, gap = 8f, frame = frame, minDesktop = 140f, minPad = 240f)
        assertEquals(PracticeLayout.widthForHeight(200f, frame), w, 0.01f)
        assertTrue(880f - 8f - w >= 240f)
        // Tan estrecho que ni el tope del 42 % (v7.7.1) deja al trackpad su mínimo: manda el mínimo.
        val narrow = PracticeLayout.desktopWidth(total = 420f, height = 340f, gap = 8f, frame = frame, minDesktop = 140f, minPad = 240f)
        assertEquals(420f - 8f - 240f, narrow, 0.01f)
    }

    @Test
    fun `en horizontal el trackpad se lleva mas de la mitad del ancho`() {
        val w = PracticeLayout.desktopWidth(total = 880f, height = 340f, gap = 8f, frame = frame, minDesktop = 140f, minPad = 240f)
        assertEquals(880f * PracticeLayout.MAX_DESKTOP_SHARE, w, 0.01f)
        assertTrue(880f - 8f - w > 880f / 2)
    }

    @Test
    fun `el aspecto de ida y vuelta es 16 a 9`() {
        val w = PracticeLayout.widthForHeight(PracticeLayout.heightForWidth(300f, frame), frame)
        assertEquals(300f, w, 0.01f)
    }

    // ---- Elementos activos ----

    private fun d() = PracticeDesktop(shapesEnabled = true)

    private fun moveTo(d: PracticeDesktop, x: Float, y: Float) = d.onAction(PointerMove((x - d.cursorX).toInt(), (y - d.cursorY).toInt()))

    @Test
    fun `el objetivo del paso en curso es el elemento activo y pasa al siguiente al completarse`() {
        val d = d()
        moveTo(d, 950f, 400f) // fuera de todo
        assertEquals(setOf(StepTarget.BUTTON), ActiveElements.of(d.stepsOf(Challenge.CLICK), d))
        // Apuntar al botón: el paso de apuntar queda hecho y el siguiente (tocar) sigue en el botón.
        moveTo(d, PracticeDesktop.BUTTON.centerX, PracticeDesktop.BUTTON.centerY)
        assertEquals(setOf(StepTarget.BUTTON), ActiveElements.of(d.stepsOf(Challenge.CLICK), d))

        val drag = d()
        moveTo(drag, 950f, 400f)
        assertEquals(setOf(StepTarget.ICON), ActiveElements.of(drag.stepsOf(Challenge.DRAG), drag))
        moveTo(drag, PracticeDesktop.ICON.centerX, PracticeDesktop.ICON.centerY)
        drag.onAction(Button(LEFT, true)) // agarra el icono: ahora toca la carpeta
        assertEquals(setOf(StepTarget.FOLDER, StepTarget.ICON), ActiveElements.of(drag.stepsOf(Challenge.DRAG), drag))
    }

    @Test
    fun `lo que esta bajo el cursor tambien se resalta`() {
        val d = d()
        moveTo(d, PracticeDesktop.TARGET_X, PracticeDesktop.TARGET_Y)
        // El reto de mover ya esta hecho (el cursor esta en la diana) y el paso en curso del clic es el boton.
        assertEquals(setOf(StepTarget.BUTTON, StepTarget.MOVE_TARGET), ActiveElements.of(d.stepsOf(Challenge.CLICK), d))
        moveTo(d, PracticeDesktop.WINDOW_IMAGE.centerX, PracticeDesktop.WINDOW_IMAGE.centerY)
        assertEquals(setOf(StepTarget.IMAGE_WINDOW), ActiveElements.of(d.stepsOf(Challenge.ZOOM), d))
    }

    @Test
    fun `los retos sin elemento no resaltan nada si el cursor esta en campo abierto`() {
        val d = d()
        moveTo(d, 950f, 400f)
        assertEquals(emptySet(), ActiveElements.of(d.stepsOf(Challenge.THREE_FINGERS), d))
    }
}
