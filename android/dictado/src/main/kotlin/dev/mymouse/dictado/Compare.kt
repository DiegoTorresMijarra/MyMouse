package dev.mymouse.dictado

import java.text.Normalizer

/** Compara lo que había que leer con lo que ha entendido el móvil. */
object Compare {
    /**
     * [lost]: palabras que no llegaron. [changed]: palabras entendidas de otra forma. [lostAtStart]: de las perdidas, las que
     * abren una línea; si se concentran aquí, se pierden al volver a escuchar tras la pausa.
     * [marked]: el texto original con las perdidas entre corchetes y las cambiadas entre paréntesis.
     */
    data class Result(val total: Int, val lost: Int, val changed: Int, val lostAtStart: Int, val marked: String) {
        val right get() = total - lost - changed
    }

    fun words(text: String): List<String> = text.split(Regex("\\s+")).filter { normalize(it).isNotEmpty() }

    /** Minúsculas, sin tildes ni signos: una tilde o una coma de menos no es una palabra perdida. */
    fun normalize(word: String): String =
        Normalizer.normalize(word.lowercase(), Normalizer.Form.NFD).filter { it.isLetterOrDigit() }

    fun compare(lines: List<String>, heard: String): Result {
        val ref = ArrayList<String>()
        val starts = HashSet<Int>()
        lines.forEach { line -> starts += ref.size; ref += words(line) }
        val a = ref.map(::normalize)
        val b = words(heard).map(::normalize)

        // Alineación de coste mínimo (perder, añadir o cambiar una palabra cuesta 1).
        val cost = Array(a.size + 1) { i -> IntArray(b.size + 1) { j -> if (i == a.size) b.size - j else if (j == b.size) a.size - i else 0 } }
        for (i in a.size - 1 downTo 0) for (j in b.size - 1 downTo 0) {
            cost[i][j] = if (a[i] == b[j]) cost[i + 1][j + 1]
            else 1 + minOf(cost[i + 1][j + 1], cost[i + 1][j], cost[i][j + 1])
        }
        var i = 0
        var j = 0
        var lost = 0
        var changed = 0
        var lostAtStart = 0
        val marked = ArrayList<String>()
        while (i < a.size) {
            when {
                j < b.size && a[i] == b[j] -> { marked += ref[i]; i++; j++ }
                j < b.size && cost[i][j] == 1 + cost[i + 1][j + 1] -> { marked += "(${ref[i]})"; changed++; i++; j++ }
                j < b.size && cost[i][j] == 1 + cost[i][j + 1] -> j++
                else -> { marked += "[${ref[i]}]"; lost++; if (i in starts) lostAtStart++; i++ }
            }
        }
        return Result(a.size, lost, changed, lostAtStart, marked.joinToString(" "))
    }
}
