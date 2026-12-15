package dev.mymouse

import android.app.Activity
import android.app.AlertDialog
import android.content.Context
import android.view.ViewGroup
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.TextView
import dev.mymouse.core.guide.ModeComparison
import dev.mymouse.core.guide.ModeComparison.Feature
import dev.mymouse.core.guide.ModeComparison.Mode

/**
 * La tabla «Qué tienes» (docs/spec-v7.8-paridad-bt-usb.md §3.4): las filas de un modo bajo su camino en «Cómo conectar», y la tabla
 * de los dos modos en «Comparar modos» (Ajustes → Conexión). Los ✅ y ❌ salen de `core` ([ModeComparison]).
 */
object ModeTable {
    fun label(ctx: Context, feature: Feature): String = ctx.getString(when (feature) {
        Feature.MOUSE_KEYBOARD_GESTURES -> R.string.mode_mouse_keyboard
        Feature.SHAPES_WITH_SHORTCUTS -> R.string.mode_shapes
        Feature.OPEN_APPS -> R.string.mode_open_apps
        Feature.MUSIC_AND_VOLUME_LEVEL -> R.string.mode_music_volume
        Feature.PC_TOOLBOX -> R.string.mode_toolbox
        Feature.NOTHING_TO_INSTALL -> R.string.mode_nothing_to_install
        Feature.NO_USB_DEBUGGING -> R.string.mode_no_usb_debugging
    })

    private fun mark(has: Boolean) = if (has) "✅" else "❌"

    /** «Qué tienes» de un modo: título y una línea por fila. */
    fun forMode(ctx: Context, mode: Mode): LinearLayout = LinearLayout(ctx).apply {
        orientation = LinearLayout.VERTICAL
        val d = ctx.resources.displayMetrics.density
        setPadding(0, (8 * d).toInt(), 0, 0)
        addView(GlassTheme.text(ctx, ctx.getString(R.string.mode_what_you_get), 14f, bold = true))
        for ((feature, has) in ModeComparison.rows(mode)) {
            addView(GlassTheme.text(ctx, mark(has) + "  " + label(ctx, feature), 14f, if (has) GlassTheme.TEXT else GlassTheme.TEXT_SECONDARY)
                .apply { setPadding(0, (2 * d).toInt(), 0, 0) })
        }
    }

    /** «Comparar modos»: la tabla de los dos modos, en un diálogo. */
    fun showComparison(activity: Activity) {
        val d = activity.resources.displayMetrics.density
        val table = LinearLayout(activity).apply {
            orientation = LinearLayout.VERTICAL
            setPadding((20 * d).toInt(), (12 * d).toInt(), (20 * d).toInt(), 0)
        }
        fun row(first: String, bt: String, usb: String, bold: Boolean) {
            val r = LinearLayout(activity).apply { orientation = LinearLayout.HORIZONTAL; setPadding(0, (4 * d).toInt(), 0, (4 * d).toInt()) }
            fun cell(text: String, weight: Float): TextView =
                GlassTheme.text(activity, text, 14f, bold = bold).also { r.addView(it, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, weight)) }
            cell(first, 2f)
            cell(bt, 1f).gravity = android.view.Gravity.CENTER
            cell(usb, 1f).gravity = android.view.Gravity.CENTER
            table.addView(r)
        }
        row("", activity.getString(R.string.mode_col_bluetooth), activity.getString(R.string.mode_col_usb), bold = true)
        for (feature in Feature.entries) {
            row(label(activity, feature), mark(ModeComparison.has(Mode.BLUETOOTH, feature)), mark(ModeComparison.has(Mode.USB, feature)), bold = false)
        }
        AlertDialog.Builder(activity)
            .setTitle(R.string.mode_compare)
            .setView(ScrollView(activity).apply { addView(table) })
            .setPositiveButton(R.string.lc_done, null)
            .show()
    }
}
