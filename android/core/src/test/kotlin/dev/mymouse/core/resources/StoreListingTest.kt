package dev.mymouse.core.resources

import java.io.File
import javax.imageio.ImageIO
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertTrue

/** La ficha de Play Store (`store/`, docs/spec-v7-guia.md §3.3): textos dentro de los límites y las imágenes con su tamaño. */
class StoreListingTest {
    private val store = File("../../store")
    private val languages = listOf("en", "es")

    private fun text(lang: String, name: String) = File(store, "$lang/$name").readText(Charsets.UTF_8).trim()

    @Test
    fun theTextsFitPlayLimits() {
        for (lang in languages) {
            assertTrue(text(lang, "title.txt").length in 1..30, "$lang título")
            assertTrue(text(lang, "short-description.txt").length in 1..80, "$lang descripción corta")
            assertTrue(text(lang, "full-description.txt").length in 1..4000, "$lang descripción larga")
        }
    }

    @Test
    fun bothLanguagesHaveTheSameFiles() {
        val files = languages.map { lang -> File(store, lang).list()!!.toSortedSet() }
        assertEquals(files[0], files[1])
    }

    @Test
    fun theImagesHaveTheSizePlayAsks() {
        val icon = ImageIO.read(File(store, "icon-512.png"))
        assertEquals(512 to 512, icon.width to icon.height)
        for (lang in languages) {
            val graphic = ImageIO.read(File(store, "$lang/feature-graphic.png"))
            assertEquals(1024 to 500, graphic.width to graphic.height, "$lang gráfico destacado")
        }
    }

    @Test
    fun theDescriptionsDoNotPromiseWhatThePlayVariantLacks() {
        // La variante de Play no se actualiza sola y no tiene modo quiosco: la ficha no debe hablar de ello.
        for (lang in languages) {
            val t = text(lang, "full-description.txt").lowercase()
            for (word in listOf("auto-update", "autoactualiz", "kiosk", "quiosco", "device owner")) assertTrue(word !in t, "$lang menciona «$word»")
        }
    }
}
