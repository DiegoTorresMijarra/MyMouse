package dev.mymouse.dictado

import org.junit.Assert.assertEquals
import org.junit.Test

class CompareTest {
    private val lines = listOf("Mañana tengo una reunión.", "Después quiero salir.")

    @Test fun todoBienSinTildesNiSignos() {
        val r = Compare.compare(lines, "manana tengo una reunion despues quiero salir")
        assertEquals(7, r.right)
        assertEquals(0, r.lost + r.changed)
    }

    @Test fun pierdeLaPrimeraPalabraDeLaLinea() {
        val r = Compare.compare(lines, "Mañana tengo una reunión quiero salir")
        assertEquals(1, r.lost)
        assertEquals(1, r.lostAtStart)
        assertEquals("Mañana tengo una reunión. [Después] quiero salir.", r.marked)
    }

    @Test fun palabraCambiadaNoEsPerdida() {
        val r = Compare.compare(lines, "Mañana tengo una unión después quiero salir")
        assertEquals(1, r.changed)
        assertEquals(0, r.lost)
    }

    @Test fun palabrasDeMasNoCuentan() = assertEquals(7, Compare.compare(lines, "eh mañana tengo una reunión y después quiero salir ya").right)

    @Test fun nada() = assertEquals(7, Compare.compare(lines, "").lost)
}
