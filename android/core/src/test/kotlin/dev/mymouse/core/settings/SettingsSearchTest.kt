package dev.mymouse.core.settings

import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertTrue

class SettingsSearchTest {
    private val rows = listOf("Fijar la app con Android", "Volver solo al bloqueo tras 30 s")

    private fun search(query: String) = SettingsSearch.visibleRows(query, "Modo bloqueado", "anclar pantalla anclada", rows)

    @Test
    fun ignoresCaseAccentsAndWordOrder() {
        assertTrue(SettingsSearch.matches("VIBRACION tecla", "Tecla con vibración"))
        assertTrue(SettingsSearch.matches("  vibr ", "Vibrar al pulsar"))
        assertFalse(SettingsSearch.matches("vibrar raton", "Vibrar al pulsar"))
    }

    @Test
    fun showsOnlyTheRowsThatMatch() = assertEquals(setOf(0), search("fijar"))

    @Test
    fun theTitleShowsTheWholeSection() = assertEquals(setOf(0, 1), search("bloqueado"))

    @Test
    fun keywordsFindTheSectionByAnotherName() = assertEquals(setOf(0, 1), search("anclar"))

    @Test
    fun nothingMatches() = assertEquals(emptySet(), search("bluetooth"))
}
