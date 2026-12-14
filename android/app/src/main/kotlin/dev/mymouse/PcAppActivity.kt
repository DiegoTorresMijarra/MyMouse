package dev.mymouse

import android.app.Activity
import android.app.AlertDialog
import android.content.ClipData
import android.content.ClipboardManager
import android.content.Intent
import android.os.Build
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.view.ViewGroup
import android.widget.LinearLayout
import android.widget.Toast
import dev.mymouse.core.btactions.BtAction
import dev.mymouse.core.btactions.BtActions
import dev.mymouse.core.update.Releases

/**
 * La app del PC (docs/spec-v7-guia.md §2.4): qué añade, cómo llegar al instalador (un enlace corto y, si el Bluetooth ya está
 * conectado, el botón que lo escribe en el PC), el aviso de SmartScreen y el paso siguiente (el cable USB).
 */
class PcAppActivity : Activity() {

    private val ui = Handler(Looper.getMainLooper())
    private var typeButtonHolder: LinearLayout? = null
    private val density get() = resources.displayMetrics.density
    private val bluetooth: BluetoothHidTransport? by lazy {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.P) BluetoothHidTransport.shared(this) else null
    }
    private val usesBluetooth get() = bluetooth != null && BluetoothActivity.hasPermissions(this)

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        val screen = GlassTheme.Screen(this, getString(R.string.pc_title))

        val what = screen.card(getString(R.string.pc_what_title))
        what.addView(GlassTheme.text(this, getString(R.string.pc_what_text), 15f))
        what.addView(GlassTheme.note(this, getString(R.string.pc_free_windows)))

        val link = screen.card(getString(R.string.pc_get_title))
        link.addView(GlassTheme.text(this, getString(R.string.pc_get_text), 15f))
        link.addView(GlassTheme.text(this, URL.removePrefix("https://"), 15f, GlassTheme.accent, bold = true).apply {
            setTextIsSelectable(true)
            setPadding(0, (8 * density).toInt(), 0, (4 * density).toInt())
        })
        val row = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL }
        row.addView(GlassTheme.button(this, getString(R.string.pc_copy_link)) {
            getSystemService(ClipboardManager::class.java).setPrimaryClip(ClipData.newPlainText("MyMouse", URL))
            Toast.makeText(this, getString(R.string.pc_link_copied), Toast.LENGTH_SHORT).show()
        })
        row.addView(GlassTheme.button(this, getString(R.string.pc_open_here)) {
            startActivity(Intent(Intent.ACTION_VIEW, android.net.Uri.parse(URL)))
        })
        link.addView(row)
        typeButtonHolder = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL }
        link.addView(typeButtonHolder)

        val smart = screen.card(getString(R.string.pc_smartscreen_title))
        smart.addView(GlassTheme.text(this, getString(R.string.pc_smartscreen_text), 15f))
        smart.addView(ArtView(this, Art.SMARTSCREEN), LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT))

        val next = screen.card(getString(R.string.pc_next_title))
        next.addView(GlassTheme.text(this, getString(R.string.pc_next_text), 15f))
        next.addView(GlassTheme.button(this, getString(R.string.pc_next_button), accent = true) {
            startActivity(Intent(this, UsbWizardActivity::class.java))
        })
        screen.setContentView()
    }

    override fun onResume() {
        super.onResume()
        val bt = bluetooth
        if (bt != null && usesBluetooth) {
            bt.statusListener = { runOnUiThread { refreshTypeButton() } }
            bt.start()
        }
        refreshTypeButton()
    }

    override fun onPause() {
        val bt = bluetooth
        if (bt != null && usesBluetooth) {
            bt.statusListener = {}
            bt.stop()
        }
        super.onPause()
    }

    /** "Escríbelo en el PC por mí": solo si el Bluetooth ya está conectado (aprovecha el emparejado rápido). */
    private fun refreshTypeButton() {
        val holder = typeButtonHolder ?: return
        holder.removeAllViews()
        val bt = bluetooth ?: return
        if (!usesBluetooth || bt.connectedHost == null) {
            holder.addView(GlassTheme.note(this, getString(R.string.pc_type_needs_bluetooth)))
            return
        }
        holder.addView(GlassTheme.button(this, getString(R.string.pc_type_for_me), accent = true) {
            AlertDialog.Builder(this)
                .setMessage(R.string.pc_type_warning)
                .setPositiveButton(R.string.pc_type_go) { _, _ -> typeOnPc(bt) }
                .setNegativeButton(R.string.guide_cancel, null)
                .show()
        })
    }

    /** Win+R, el enlace e Intro, con una pausa para que se abra el cuadro de Ejecutar. Usa la distribución del modo teclado. */
    private fun typeOnPc(bt: BluetoothHidTransport) {
        if (!bt.runAction(BtActions.parseKeys("Win+R"))) return
        ui.postDelayed({ bt.runAction(BtAction.Text(URL)) }, OPEN_RUN_MS)
        ui.postDelayed({ bt.runAction(BtActions.parseKeys("Enter")) }, OPEN_RUN_MS + TYPING_MS)
        Toast.makeText(this, getString(R.string.pc_typing), Toast.LENGTH_LONG).show()
    }

    private companion object {
        /**
         * La sección «Windows» del README: explica qué bajar e instalar y enlaza a las releases. Corto y fácil de teclear.
         * No se usa `/releases/latest`: todas las releases son prerelease y GitHub lo resuelve en un 404 (spec v7.8 §4).
         */
        val URL = "https://github.com/${Releases.REPOSITORY}#windows"
        const val OPEN_RUN_MS = 900L
        const val TYPING_MS = 2_500L
    }
}
