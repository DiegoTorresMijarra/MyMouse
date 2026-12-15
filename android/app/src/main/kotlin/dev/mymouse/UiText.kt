package dev.mymouse

import android.content.Context
import dev.mymouse.core.btactions.BtAction
import dev.mymouse.core.btactions.BtActions
import dev.mymouse.core.hid.ConsumerKey
import dev.mymouse.core.hid.HidKeys
import dev.mymouse.core.hid.HidSendStats
import dev.mymouse.core.keyboard.KeySize
import dev.mymouse.core.keyboard.KeyboardLayoutSetting
import dev.mymouse.core.shapes.RejectReason
import dev.mymouse.core.shapes.ShapeCatalog
import kotlin.math.roundToInt

/**
 * Los textos que el núcleo identifica solo con un id (formas, temas, distribuciones, teclas…). El núcleo no tiene idioma:
 * aquí cada id se traduce con los recursos del móvil (`values/` en inglés y `values-es/`).
 */
object UiText {
    /** Nombre de una forma: las del catálogo con texto lo traducen; las demás (V, Z, ✓…) son símbolos y se muestran tal cual. */
    fun shape(ctx: Context, id: String): String = when (id) {
        "line-right" -> ctx.getString(R.string.shape_line_right)
        "line-left" -> ctx.getString(R.string.shape_line_left)
        "line-up" -> ctx.getString(R.string.shape_line_up)
        "line-down" -> ctx.getString(R.string.shape_line_down)
        "circle" -> ctx.getString(R.string.shape_circle)
        "triangle" -> ctx.getString(R.string.shape_triangle)
        "square" -> ctx.getString(R.string.shape_square)
        else -> ShapeCatalog.BY_ID[id]?.let { symbolOf(it.id) } ?: id.removePrefix(ShapeStore.CUSTOM_PREFIX)
    }

    private fun symbolOf(id: String): String = when (id) {
        "v" -> "V"; "caret" -> "Λ"; "lt" -> "<"; "gt" -> ">"; "check" -> "✓"; "z" -> "Z"; "s" -> "S"; "l" -> "L"
        else -> id
    }

    /** Por qué no se reconoció una forma, en el idioma del móvil. */
    fun reject(ctx: Context, reason: RejectReason, other: String?): String = when (reason) {
        RejectReason.EMPTY_STROKE -> ctx.getString(R.string.reject_empty_stroke)
        RejectReason.TOO_SMALL -> ctx.getString(R.string.reject_too_small)
        RejectReason.NO_ACTIVE_SHAPES -> ctx.getString(R.string.reject_no_active_shapes)
        RejectReason.NOT_RECOGNIZED -> ctx.getString(R.string.reject_not_recognized)
        RejectReason.TIMEOUT -> ctx.getString(R.string.reject_timeout)
        RejectReason.CANCELLED -> ctx.getString(R.string.reject_cancelled)
        RejectReason.NO_RECOGNIZER -> ctx.getString(R.string.reject_no_recognizer)
        RejectReason.AMBIGUOUS -> ctx.getString(R.string.reject_ambiguous, other?.let { shape(ctx, it) }.orEmpty())
    }

    fun theme(ctx: Context, id: String, fallback: String): String = when (id) {
        "universe" -> ctx.getString(R.string.theme_universe)
        "midnight" -> ctx.getString(R.string.theme_midnight)
        "graphite" -> ctx.getString(R.string.theme_graphite)
        "ocean" -> ctx.getString(R.string.theme_ocean)
        "aurora" -> ctx.getString(R.string.theme_aurora)
        "oled" -> ctx.getString(R.string.theme_oled)
        "nebula" -> ctx.getString(R.string.theme_nebula)
        else -> fallback
    }

    fun accent(ctx: Context, id: String, fallback: String): String = when (id) {
        "steel" -> ctx.getString(R.string.accent_steel)
        "lavender" -> ctx.getString(R.string.accent_lavender)
        "turquoise" -> ctx.getString(R.string.accent_turquoise)
        "green" -> ctx.getString(R.string.accent_green)
        "amber" -> ctx.getString(R.string.accent_amber)
        "pink" -> ctx.getString(R.string.accent_pink)
        "white" -> ctx.getString(R.string.accent_white)
        else -> fallback
    }

    fun layout(ctx: Context, id: String): String = when (id) {
        "es" -> ctx.getString(R.string.layout_es)
        "us" -> ctx.getString(R.string.layout_us)
        else -> id
    }

    fun layoutSetting(ctx: Context, setting: KeyboardLayoutSetting): String = when (setting) {
        KeyboardLayoutSetting.AUTO -> ctx.getString(R.string.layout_auto)
        KeyboardLayoutSetting.ES -> layout(ctx, "es")
        KeyboardLayoutSetting.US -> layout(ctx, "us")
    }

    fun keySize(ctx: Context, size: KeySize): String = ctx.getString(when (size) {
        KeySize.SMALL -> R.string.size_small
        KeySize.MEDIUM -> R.string.size_medium
        KeySize.LARGE -> R.string.size_large
    })

    /** Etiqueta de una tecla del selector del editor de atajos. */
    fun key(ctx: Context, key: HidKeys.Key): String = when (key.name) {
        "Home" -> ctx.getString(R.string.key_Home)
        "End" -> ctx.getString(R.string.key_End)
        "PageUp" -> ctx.getString(R.string.key_PageUp)
        "PageDown" -> ctx.getString(R.string.key_PageDown)
        "Delete" -> ctx.getString(R.string.key_Delete)
        "Backspace" -> ctx.getString(R.string.key_Backspace)
        "Enter" -> ctx.getString(R.string.key_Enter)
        "Space" -> ctx.getString(R.string.key_Space)
        "PrintScreen" -> ctx.getString(R.string.key_PrintScreen)
        else -> key.label
    }

    /** Etiqueta de un bloque del teclado (`arrows`, `nav`…) para la barra de estado. */
    fun keyboardBlock(ctx: Context, id: String): String = when (id) {
        "arrows" -> ctx.getString(R.string.kbblock_arrows)
        "nav" -> ctx.getString(R.string.kbblock_nav)
        "num" -> ctx.getString(R.string.kbblock_num)
        "numonly" -> ctx.getString(R.string.kbblock_numonly)
        "fn" -> ctx.getString(R.string.kbblock_fn)
        else -> id
    }

    fun media(ctx: Context, key: ConsumerKey): String = when (BtActions.mediaOption(key).name) {
        "PlayPause" -> ctx.getString(R.string.media_PlayPause)
        "Next" -> ctx.getString(R.string.media_Next)
        "Previous" -> ctx.getString(R.string.media_Previous)
        "VolumeUp" -> ctx.getString(R.string.media_VolumeUp)
        "VolumeDown" -> ctx.getString(R.string.media_VolumeDown)
        "Mute" -> ctx.getString(R.string.media_Mute)
        else -> ""
    }

    /** Nombre de un atajo predefinido (docs/spec-v7.8-paridad-bt-usb.md §3.2), por su id en `core`. */
    fun preset(ctx: Context, id: String): String = when (id) {
        "lock" -> ctx.getString(R.string.preset_lock)
        "desktop" -> ctx.getString(R.string.preset_desktop)
        "screenshot" -> ctx.getString(R.string.preset_screenshot)
        "explorer" -> ctx.getString(R.string.preset_explorer)
        "close" -> ctx.getString(R.string.preset_close)
        "copy" -> ctx.getString(R.string.preset_copy)
        "paste" -> ctx.getString(R.string.preset_paste)
        "undo" -> ctx.getString(R.string.preset_undo)
        else -> id
    }

    /** Un atajo como se ve en pantalla: `Ctrl+Inicio`. */
    fun keys(ctx: Context, keys: BtAction.Keys): String = buildList {
        if (keys.modifiers and HidKeys.MOD_CTRL != 0) add("Ctrl")
        if (keys.modifiers and HidKeys.MOD_SHIFT != 0) add("Shift")
        if (keys.modifiers and HidKeys.MOD_ALT != 0) add("Alt")
        if (keys.modifiers and HidKeys.MOD_GUI != 0) add("Win")
        if (keys.key != 0) add(HidKeys.PICKER.firstOrNull { it.usage == keys.key }?.let { key(ctx, it) } ?: "0x%02X".format(keys.key))
    }.joinToString("+")

    /** Texto corto de lo que hace una acción por Bluetooth. */
    fun action(ctx: Context, action: BtAction): String = when (action) {
        is BtAction.Keys -> BtActions.presetOf(action)?.let { preset(ctx, it.id) } ?: keys(ctx, action)
        is BtAction.KeySequence -> action.chords.joinToString(", ") { keys(ctx, it) }
        is BtAction.Media -> media(ctx, action.key)
        is BtAction.Text -> ctx.getString(R.string.action_write,
            action.text.let { if (it.length > 20) it.take(20) + "…" else it }.replace('\n', ' '))
        BtAction.Keyboard -> ctx.getString(R.string.action_open_keyboard)
    }

    /** "120 rep/s · 8 ms" mientras haya envíos, o "en reposo". */
    fun statsLabel(ctx: Context, s: HidSendStats.Snapshot): String = when {
        s.reportsPerSecond == 0 -> ctx.getString(R.string.stats_idle)
        s.avgIntervalMs == null -> ctx.getString(R.string.stats_label_no_interval, s.reportsPerSecond)
        else -> ctx.getString(R.string.stats_label, s.reportsPerSecond, (s.avgIntervalMs ?: 0.0).roundToInt())
    }

    /** Texto largo para el diagnóstico. */
    fun statsDetail(ctx: Context, s: HidSendStats.Snapshot): String {
        if (s.reportsPerSecond == 0) return ctx.getString(R.string.stats_detail_idle)
        fun ms(v: Double?) = v?.let { ((it * 10).roundToInt() / 10.0).toString() } ?: "—"
        val failures = if (s.failures > 0) ctx.getString(R.string.stats_detail_failures, s.failures) else ""
        return ctx.getString(R.string.stats_detail, s.reportsPerSecond, ms(s.avgIntervalMs), ms(s.avgSendMs), failures)
    }
    // ---- La guía (docs/spec-v7-guia.md §2) ----

    fun tip(ctx: Context, tip: dev.mymouse.core.guide.Tip): String = ctx.getString(when (tip) {
        dev.mymouse.core.guide.Tip.CLOSE_FINGERS -> R.string.tip_close_fingers
        dev.mymouse.core.guide.Tip.PALM_EDGE -> R.string.tip_palm_edge
        dev.mymouse.core.guide.Tip.TRY_PRACTICE -> R.string.tip_try_practice
        dev.mymouse.core.guide.Tip.SCROLL_TOGETHER -> R.string.tip_scroll_together
        dev.mymouse.core.guide.Tip.POINTER_PRECISION -> R.string.tip_pointer_precision
    })

    fun challenge(ctx: Context, c: dev.mymouse.core.guide.Challenge): String = ctx.getString(when (c) {
        dev.mymouse.core.guide.Challenge.MOVE -> R.string.challenge_move
        dev.mymouse.core.guide.Challenge.CLICK -> R.string.challenge_click
        dev.mymouse.core.guide.Challenge.RIGHT_CLICK -> R.string.challenge_right_click
        dev.mymouse.core.guide.Challenge.SCROLL -> R.string.challenge_scroll
        dev.mymouse.core.guide.Challenge.DRAG -> R.string.challenge_drag
        dev.mymouse.core.guide.Challenge.ZOOM -> R.string.challenge_zoom
        dev.mymouse.core.guide.Challenge.THREE_FINGERS -> R.string.challenge_three
        dev.mymouse.core.guide.Challenge.FOUR_FINGERS -> R.string.challenge_four
        dev.mymouse.core.guide.Challenge.SHAPE -> R.string.challenge_shape
    })

    /** El texto de un paso de la práctica (v7.3). */
    fun step(ctx: Context, s: dev.mymouse.core.guide.PracticeStep): String = ctx.getString(when (s) {
        dev.mymouse.core.guide.PracticeStep.MOVE_TO_TARGET -> R.string.step_move
        dev.mymouse.core.guide.PracticeStep.CLICK_AIM -> R.string.step_click_aim
        dev.mymouse.core.guide.PracticeStep.CLICK_TAP -> R.string.step_click_tap
        dev.mymouse.core.guide.PracticeStep.RIGHT_AIM -> R.string.step_right_aim
        dev.mymouse.core.guide.PracticeStep.RIGHT_TAP -> R.string.step_right_tap
        dev.mymouse.core.guide.PracticeStep.SCROLL_DOWN -> R.string.step_scroll
        dev.mymouse.core.guide.PracticeStep.DRAG_GRAB -> R.string.step_drag_grab
        dev.mymouse.core.guide.PracticeStep.DRAG_DROP -> R.string.step_drag_drop
        dev.mymouse.core.guide.PracticeStep.ZOOM_PINCH -> R.string.step_zoom
        dev.mymouse.core.guide.PracticeStep.THREE_UP -> R.string.step_three_up
        dev.mymouse.core.guide.PracticeStep.THREE_DOWN -> R.string.step_three_down
        dev.mymouse.core.guide.PracticeStep.THREE_SIDE -> R.string.step_three_side
        dev.mymouse.core.guide.PracticeStep.FOUR_OPEN -> R.string.step_four_open
        dev.mymouse.core.guide.PracticeStep.FOUR_CLOSE -> R.string.step_four_close
        dev.mymouse.core.guide.PracticeStep.SHAPE_DRAW -> R.string.step_shape
    })

    /** El nombre de un reto con "(opcional)" si lo es. */
    fun challengeLabel(ctx: Context, c: dev.mymouse.core.guide.Challenge): String =
        if (c.optional) ctx.getString(R.string.prac_chip_optional, challenge(ctx, c)) else challenge(ctx, c)
}
