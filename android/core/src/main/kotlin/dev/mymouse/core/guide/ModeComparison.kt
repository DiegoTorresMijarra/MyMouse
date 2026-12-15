package dev.mymouse.core.guide

/**
 * Qué da cada modo de conexión (docs/spec-v7.8-paridad-bt-usb.md §3.4): la tabla «Qué tienes» de «Cómo conectar» y de
 * Ajustes → Conexión → «Comparar modos». La app pone el texto de cada fila en el idioma del móvil. Se actualiza cuando se cierra
 * algún hueco de la paridad (por ejemplo, si llega «Abrir app» por Bluetooth).
 */
object ModeComparison {
    enum class Feature(val bluetooth: Boolean, val usb: Boolean) {
        MOUSE_KEYBOARD_GESTURES(bluetooth = true, usb = true),
        SHAPES_WITH_SHORTCUTS(bluetooth = true, usb = true),
        OPEN_APPS(bluetooth = false, usb = true),
        MUSIC_AND_VOLUME_LEVEL(bluetooth = false, usb = true),
        PC_TOOLBOX(bluetooth = false, usb = true),
        NOTHING_TO_INSTALL(bluetooth = true, usb = false),
        NO_USB_DEBUGGING(bluetooth = true, usb = false),
    }

    enum class Mode { BLUETOOTH, USB }

    fun has(mode: Mode, feature: Feature): Boolean = when (mode) {
        Mode.BLUETOOTH -> feature.bluetooth
        Mode.USB -> feature.usb
    }

    /** Las filas de un modo, en el orden de la tabla, con ✅ o ❌. */
    fun rows(mode: Mode): List<Pair<Feature, Boolean>> = Feature.entries.map { it to has(mode, it) }
}
