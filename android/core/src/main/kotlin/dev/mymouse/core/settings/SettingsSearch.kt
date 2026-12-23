package dev.mymouse.core.settings

import java.text.Normalizer

/** El buscador de Ajustes: qué filas de una sección se ven con lo que se ha escrito. Sin distinguir mayúsculas ni tildes. */
object SettingsSearch {
    private val MARKS = Regex("\\p{Mn}+")
    private val SPACES = Regex("\\s+")

    private fun normalize(text: String) = MARKS.replace(Normalizer.normalize(text, Normalizer.Form.NFD), "").lowercase()

    /** ¿Están en [text] todas las palabras de [query]? En cualquier orden, y valen a medias («vibr» encuentra «vibrar»). */
    fun matches(query: String, text: String): Boolean {
        val target = normalize(text)
        return words(query).all { it in target }
    }

    private fun words(query: String) = normalize(query).trim().split(SPACES).filter { it.isNotEmpty() }

    /**
     * Los índices de [rows] que se ven. Si coincide el título, la sección entera; si no, las filas que coinciden; y si no hay ninguna
     * pero coinciden las [keywords] (otras formas de llamarla), también entera. Vacío: la sección no sale.
     */
    fun visibleRows(query: String, title: String, keywords: String, rows: List<String>): Set<Int> {
        val all = rows.indices.toSet()
        if (matches(query, title)) return all
        val found = all.filter { matches(query, rows[it]) }.toSet()
        return found.ifEmpty { if (matches(query, "$title $keywords")) all else emptySet() }
    }
}
