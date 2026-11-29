package dev.mymouse

import android.app.Activity
import android.bluetooth.BluetoothAdapter
import android.bluetooth.BluetoothManager
import android.content.Intent
import android.os.Build
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.os.SystemClock
import android.view.ViewGroup
import android.widget.LinearLayout
import androidx.annotation.RequiresApi
import dev.mymouse.core.gesture.TrackpadEngine

/**
 * Emparejar rápido por Bluetooth, paso a paso (docs/spec-v7-guia.md §2.3), encima de lo que ya hace [BluetoothActivity]:
 * 1. Permisos, explicando para qué sirven. 2. Hacer el móvil visible y decir qué hacer en Windows. 3. Esperar a que el PC conecte
 * (comprobación real: pasa solo cuando el transporte dice que está conectado). 4. Probar el cursor con un trackpad de verdad.
 * Si en 60 s no conecta, salen las causas habituales y el botón del diagnóstico.
 */
@RequiresApi(Build.VERSION_CODES.P)
class BtWizardActivity : Activity() {

    private enum class Step { PERMISSIONS, PAIR, TEST }

    private lateinit var transport: BluetoothHidTransport
    private var step = Step.PAIR
    private var waitStartedAt = 0L
    private var troubleShown = false
    private var testFailed = false
    private var trackpad: TrackpadView? = null
    private val ui = Handler(Looper.getMainLooper())
    private val density get() = resources.displayMetrics.density
    private val tick = object : Runnable {
        override fun run() {
            check()
            ui.postDelayed(this, 1_000)
        }
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        transport = BluetoothHidTransport.shared(this)
        step = if (BluetoothActivity.hasPermissions(this)) Step.PAIR else Step.PERMISSIONS
        waitStartedAt = SystemClock.elapsedRealtime()
        render()
    }

    override fun onResume() {
        super.onResume()
        transport.statusListener = { runOnUiThread { check() } }
        transport.eventListener = {}
        if (BluetoothActivity.hasPermissions(this)) transport.start()
        check()
        ui.post(tick)
    }

    override fun onPause() {
        ui.removeCallbacks(tick)
        transport.statusListener = {}
        if (BluetoothActivity.hasPermissions(this)) transport.stop()
        super.onPause()
    }

    /** Lo que se comprueba cada segundo: ¿ya conectó el PC? ¿pasaron 60 s esperando? */
    private fun check() {
        if (isFinishing) return
        val connected = transport.connectedHost != null
        when (step) {
            Step.PERMISSIONS -> if (BluetoothActivity.hasPermissions(this)) {
                transport.start()
                go(Step.PAIR)
            }

            Step.PAIR -> when {
                connected -> go(Step.TEST)
                !troubleShown && SystemClock.elapsedRealtime() - waitStartedAt >= WAIT_MS -> {
                    troubleShown = true
                    render()
                }
            }

            Step.TEST -> trackpad?.connected = connected
        }
    }

    private fun go(next: Step) {
        step = next
        if (next == Step.PAIR) {
            waitStartedAt = SystemClock.elapsedRealtime()
            troubleShown = false
        }
        render()
    }

    private fun render() {
        trackpad = null
        val screen = GlassTheme.Screen(this, getString(R.string.btw_title))
        when (step) {
            Step.PERMISSIONS -> permissions(screen)
            Step.PAIR -> pair(screen)
            Step.TEST -> test(screen)
        }
        screen.setContentView()
    }

    private fun permissions(screen: GlassTheme.Screen) {
        val card = screen.card(getString(R.string.btw_step_permissions))
        card.addView(GlassTheme.text(this, getString(R.string.btw_permissions_why), 15f))
        card.addView(GlassTheme.button(this, getString(R.string.bt_grant_permission), accent = true) {
            requestPermissions(BluetoothActivity.PERMISSIONS, REQUEST_PERMISSIONS)
        })
    }

    private fun pair(screen: GlassTheme.Screen) {
        val card = screen.card(getString(R.string.btw_step_pair))
        card.addView(GlassTheme.text(this, getString(R.string.btw_discoverable_first), 15f))
        card.addView(GlassTheme.button(this, getString(R.string.bt_make_discoverable), accent = true) {
            // Mientras Windows empareja salen diálogos del sistema: el registro HID se mantiene 3 minutos pase lo que pase.
            transport.holdRegistration(HOLD_PAIRING_MS)
            startActivity(Intent(BluetoothAdapter.ACTION_REQUEST_DISCOVERABLE).putExtra(BluetoothAdapter.EXTRA_DISCOVERABLE_DURATION, 180))
        })
        val pc = screen.card(getString(R.string.btw_step_pc))
        pc.addView(GlassTheme.text(this, getString(R.string.btw_on_the_pc, phoneName()), 15f))
        pc.addView(ArtView(this, Art.WINDOWS_BLUETOOTH), LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT))
        val wait = screen.card(getString(R.string.btw_step_wait))
        wait.addView(GlassTheme.text(this, getString(R.string.btw_waiting), 15f, GlassTheme.AMBER))
        if (troubleShown) {
            wait.addView(GlassTheme.text(this, getString(R.string.btw_trouble_title), 15f, bold = true).apply { setPadding(0, (12 * density).toInt(), 0, 0) })
            wait.addView(GlassTheme.note(this, getString(R.string.btw_trouble_causes)))
            val row = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL }
            row.addView(GlassTheme.button(this, getString(R.string.btw_open_diagnostics), accent = true) {
                startActivity(Intent(this, BluetoothActivity::class.java).putExtra(BluetoothActivity.EXTRA_SHOW_DIAGNOSTICS, true))
            })
            row.addView(GlassTheme.button(this, getString(R.string.btw_keep_waiting)) { go(Step.PAIR) })
            wait.addView(row)
        }
    }

    private fun test(screen: GlassTheme.Screen) {
        val card = screen.card(getString(R.string.btw_step_test))
        val host = transport.connectedHost?.let { transport.nameOf(it) }
        card.addView(GlassTheme.text(this, getString(R.string.btw_connected, host ?: "PC"), 15f, GlassTheme.GREEN))
        card.addView(GlassTheme.text(this, getString(R.string.btw_move_finger), 16f, bold = true).apply { setPadding(0, (8 * density).toInt(), 0, (8 * density).toInt()) })
        // Un trackpad de verdad: lo que se haga aquí mueve el cursor del PC.
        val settings = AppSettings.load(this)
        val pad = TrackpadView(this, TrackpadEngine(settings.trackpadConfig().copy(gestureFingers = 0), null), transport::send).apply {
            connected = transport.connectedHost != null
            showCheatSheet = false
            framed = true
        }
        trackpad = pad
        card.addView(pad, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, (220 * density).toInt()))
        val row = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL }
        row.addView(GlassTheme.button(this, getString(R.string.btw_yes), accent = true) {
            updateSettings { it.copy(connection = AppSettings.Connection.BLUETOOTH) }
            startActivity(Intent(this, PracticeActivity::class.java))
            finish()
        })
        row.addView(GlassTheme.button(this, getString(R.string.btw_no)) {
            testFailed = true
            render()
        })
        card.addView(row)
        if (testFailed) {
            val help = screen.card(getString(R.string.btw_no_cursor_title))
            help.addView(GlassTheme.note(this, getString(R.string.btw_no_cursor_tips)))
            help.addView(GlassTheme.button(this, getString(R.string.btw_open_diagnostics), accent = true) {
                startActivity(Intent(this, BluetoothActivity::class.java).putExtra(BluetoothActivity.EXTRA_SHOW_DIAGNOSTICS, true))
            })
        }
    }

    /** El nombre con el que Windows ve el móvil. */
    private fun phoneName(): String = try {
        getSystemService(BluetoothManager::class.java)?.adapter?.name ?: Build.MODEL
    } catch (e: SecurityException) {
        Build.MODEL
    }

    override fun onRequestPermissionsResult(requestCode: Int, permissions: Array<out String>, grantResults: IntArray) {
        super.onRequestPermissionsResult(requestCode, permissions, grantResults)
        check()
    }

    private companion object {
        const val REQUEST_PERMISSIONS = 1
        const val HOLD_PAIRING_MS = 180_000L
        const val WAIT_MS = 60_000L
    }
}
