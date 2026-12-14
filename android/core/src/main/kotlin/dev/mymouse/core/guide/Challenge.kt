package dev.mymouse.core.guide

/**
 * Los retos de la zona de práctica (docs/spec-v7-guia.md §2.6). El orden es el de la lista en pantalla.
 * Un reto [optional] se puede saltar y no cuenta para dar la práctica por completada (v7.3: en muchos Android el sistema se
 * queda con los gestos de 3 dedos y la app no los recibe).
 */
enum class Challenge(val id: String, val optional: Boolean = false) {
    MOVE("move"),
    CLICK("click"),
    RIGHT_CLICK("right_click"),
    SCROLL("scroll"),
    DRAG("drag"),
    ZOOM("zoom"),
    THREE_FINGERS("three_fingers", optional = true),
    FOUR_FINGERS("four_fingers"),

    /** Dibujar una forma activada. Solo cuenta si hay alguna forma activada. */
    SHAPE("shape");

    companion object {
        /** Los retos que se pueden superar: el de la forma solo si hay alguna forma activada. */
        fun available(shapesEnabled: Boolean): List<Challenge> = entries.filter { it != SHAPE || shapesEnabled }

        /** Los que hay que superar para dar la práctica por completada: los disponibles menos los opcionales. */
        fun required(shapesEnabled: Boolean): List<Challenge> = available(shapesEnabled).filter { !it.optional }

        /** Lee la lista guardada (`move,click`). Los ids desconocidos se ignoran. */
        fun parse(text: String?): Set<Challenge> =
            text.orEmpty().split(',').mapNotNull { id -> entries.firstOrNull { it.id == id.trim() } }.toSet()

        fun format(set: Set<Challenge>): String = entries.filter { it in set }.joinToString(",") { it.id }
    }
}

/** Los consejos al vuelo (docs/spec-v7-guia.md §2.7). */
enum class Tip(val id: String, val detectable: Boolean = true) {
    CLOSE_FINGERS("close_fingers"),
    PALM_EDGE("palm_edge"),
    TRY_PRACTICE("try_practice"),
    SCROLL_TOGETHER("scroll_together"),

    /** Solo está en la guía: no hay forma de detectarlo desde el móvil. */
    POINTER_PRECISION("pointer_precision", detectable = false);

    companion object {
        fun parse(text: String?): Set<Tip> =
            text.orEmpty().split(',').mapNotNull { id -> entries.firstOrNull { it.id == id.trim() } }.toSet()

        fun format(set: Set<Tip>): String = entries.filter { it in set }.joinToString(",") { it.id }
    }
}
