package dev.mymouse

import android.app.Activity
import android.content.Intent
import android.os.Build
import android.os.Bundle
import android.view.View
import android.view.ViewGroup
import android.widget.LinearLayout
import dev.mymouse.core.guide.ModeComparison

/**
 * Elegir cómo conectar (docs/spec-v7-guia.md §2.2): tres caminos en una pantalla, el primero destacado.
 * Hoy la app del PC solo habla con el móvil por cable (por Bluetooth el móvil es un ratón y teclado, sin canal de datos), así que
 * "App del PC" y "Cable USB" son dos pasos del mismo camino completo: la tabla «Qué tienes» va bajo Bluetooth y bajo la app del PC.
 */
class ConnectActivity : Activity() {
    private val density get() = resources.displayMetrics.density

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        val screen = GlassTheme.Screen(this, getString(R.string.conn_title))
        val btSupported = Build.VERSION.SDK_INT >= Build.VERSION_CODES.P
        screen.card(null).addView(GlassTheme.text(this, getString(R.string.conn_intro), 15f, GlassTheme.TEXT_SECONDARY))

        option(screen, getString(R.string.conn_bt_title), getString(R.string.conn_bt_for), getString(R.string.conn_bt_gets), highlighted = true,
            note = if (btSupported) null else getString(R.string.conn_bt_unsupported), mode = ModeComparison.Mode.BLUETOOTH) {
            if (btSupported) startActivity(Intent(this, BtWizardActivity::class.java))
        }
        option(screen, getString(R.string.conn_pc_title), getString(R.string.conn_pc_for), getString(R.string.conn_pc_gets), mode = ModeComparison.Mode.USB) {
            startActivity(Intent(this, PcAppActivity::class.java))
        }
        option(screen, getString(R.string.conn_usb_title), getString(R.string.conn_usb_for), getString(R.string.conn_usb_gets)) {
            startActivity(Intent(this, UsbWizardActivity::class.java))
        }
        screen.card(null).addView(GlassTheme.note(this, getString(R.string.conn_pc_needs_cable)))
        screen.setContentView()
    }

    private fun option(screen: GlassTheme.Screen, title: String, forWho: String, gets: String, highlighted: Boolean = false, note: String? = null, mode: ModeComparison.Mode? = null, onClick: () -> Unit) {
        val card = screen.card(null)
        if (highlighted) card.background = GlassTheme.rounded(this, GlassTheme.ELEVATED, GlassTheme.RADIUS_CARD, GlassTheme.accent)
        card.addView(GlassTheme.text(this, title, 18f, bold = true))
        card.addView(GlassTheme.text(this, forWho, 14f, GlassTheme.TEXT_SECONDARY).apply { setPadding(0, (4 * density).toInt(), 0, 0) })
        card.addView(GlassTheme.text(this, gets, 14f).apply { setPadding(0, (4 * density).toInt(), 0, 0) })
        note?.let { card.addView(GlassTheme.text(this, it, 13f, GlassTheme.AMBER).apply { setPadding(0, (6 * density).toInt(), 0, 0) }) }
        mode?.let { card.addView(ModeTable.forMode(this, it)) } // «Qué tienes» (docs/spec-v7.8-paridad-bt-usb.md §3.4)
        card.addView(GlassTheme.button(this, getString(if (highlighted) R.string.conn_recommended else R.string.conn_choose), accent = highlighted, onClick = onClick))
        card.setOnClickListener { onClick() }
        card.layoutParams = (card.layoutParams as LinearLayout.LayoutParams).apply { width = ViewGroup.LayoutParams.MATCH_PARENT }
        card.visibility = View.VISIBLE
    }
}
