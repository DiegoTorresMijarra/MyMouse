package dev.mymouse.core.btactions

import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertNotEquals

/** Prueba de la distribución del teclado del PC (docs/spec-v7.8-paridad-bt-usb.md §3.3). */
class LayoutCheckTest {
    private val es = KeyboardLayouts.ES
    private val us = KeyboardLayouts.US

    @Test
    fun eachLayoutReadsBackWhatItTypes() {
        for (layout in KeyboardLayouts.ALL) {
            val all = (32..0x24FF).map { it.toChar() }.filter { layout.supports(it) }.joinToString("") + "\n\t"
            assertEquals(all, layout.decode(layout.typeStrokes(all)), layout.id)
        }
    }

    @Test
    fun expectedIsTheSampleTheLayoutCanType() {
        assertEquals("ñ@\"/;", KeyboardLayouts.checkExpected(es))
        assertEquals("@\"/;", KeyboardLayouts.checkExpected(us)) // la ñ no está en inglés
        assertEquals(KeyboardLayouts.checkExpected(es), KeyboardLayouts.checkSeen(es, es))
        assertEquals(KeyboardLayouts.checkExpected(us), KeyboardLayouts.checkSeen(us, us))
    }

    @Test
    fun spanishPhoneOnEnglishPc() {
        // ñ → ;  AltGr+2 no escribe nada en inglés  " → @  / → &  ; → <
        assertEquals(";@&<", KeyboardLayouts.checkSeen(es, us))
    }

    @Test
    fun englishPhoneOnSpanishPc() {
        // @ (Shift+2) → "   " (Shift+') es la diéresis muerta, que no combina con - y sale suelta   / → -   ; → ñ
        assertEquals("\"¨-ñ", KeyboardLayouts.checkSeen(us, es))
    }

    @Test
    fun alternativesAreTheOtherLayoutsAndLookDifferent() {
        for (configured in KeyboardLayouts.ALL) {
            val alternatives = KeyboardLayouts.checkAlternatives(configured)
            assertEquals(KeyboardLayouts.ALL.size - 1, alternatives.size)
            for ((layout, seen) in alternatives) {
                assertNotEquals(configured.id, layout.id)
                assertNotEquals(KeyboardLayouts.checkExpected(configured), seen, "${configured.id} en ${layout.id}")
            }
        }
    }

    @Test
    fun deadKeysCombineWithVowels() {
        assertEquals("canción", es.decode(es.typeStrokes("canción")))
        assertEquals("´", es.decode(es.typeStrokes("´")))
    }
}
