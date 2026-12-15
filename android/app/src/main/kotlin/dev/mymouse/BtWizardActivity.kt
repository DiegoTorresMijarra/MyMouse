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
import dev.mymouse.core.guide.ConnectionWizard
import dev.mymouse.core.guide.ConnectionWizard.BtStep

/**
 * Emparejar rápido por Bluetooth, paso a paso (docs/spec-v7-guia.md §2.3), encima de lo que ya hace [BluetoothActivity]:
 * 1. Permisos, explicando para qué sirven. 2. Hacer el móvil visible y decir qué hacer en Windows. 3. Esperar a que el PC conecte
 * (comprobación real: pasa solo cuando el transporte dice que está conectado). 4. Probar el cursor con un trackpad de verdad y,
 * si se quiere, la distribución del teclado ([LayoutCheck]).
 * Si en 60 s no conecta, salen las causas habituales y el botón del diagnóstico.
 */
@RequiresApi(Build.VERSION_CODES.P)
class BtWizardActivity : Activity() {

    private lateinit var transport: BluetoothHidTransport
    private var step = BtStep.PAIR
    private var waitStartedAt = 0L
    private var troubleShown = false
    private var testFailed = false
    private var started = false // este asistente ha contado como usuario del transporte (start/stop siempre en pareja)
    private var statusView: android.widget.TextView? = null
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
        step = ConnectionWizard.nextBt(BtStep.PAIR, BluetoothActivity.hasPermissions(this), transport.connectedHost != null)
        waitStartedAt = SystemClock.elapsedRealtime()
        if (step == BtStep.TEST) useBluetooth()
        render()
    }

    override fun onResume() {
        super.onResume()
        transport.statusListener = { runOnUiThread { check() } }
        transport.eventListener = {}
        transport.connectNewBonds = true // primer emparejado: si Windows no abre el enlace HID, se le intenta conectar desde el móvil
        check()
        ui.post(tick)
    }

    override fun onPause() {
        ui.removeCallbacks(tick)
        transport.statusListener = {}
        transport.connectNewBonds = false
        stopTransport()
        super.onPause()
    }

    private fun startTransport() {
        if (started) return
        started = true
        transport.start()
    }

    private fun stopTransport() {
        if (!started) return
        started = false
        transport.stop()
    }

    /**
     * Lo que se comprueba cada segundo y con cada cambio de estado del transporte: permisos, ¿ya conectó el PC?, ¿pasaron 60 s
     * esperando? El paso lo decide `core` ([ConnectionWizard.nextBt]) con esos hechos reales.
     */
    private fun check() {
        if (isFinishing) return
        val granted = BluetoothActivity.hasPermissions(this)
        if (granted) startTransport() else stopTransport()
        val connected = transport.connectedHost != null
        val next = ConnectionWizard.nextBt(step, granted, connected)
        if (next != step) {
            go(next)
            return
        }
        when (step) {
            BtStep.PERMISSIONS -> Unit

            BtStep.PAIR -> {
                transport.ensureRunning() // Bluetooth encendido mientras tanto, o perfil HID cerrado por el sistema
                if (!troubleShown && ConnectionWizard.showTrouble(SystemClock.elapsedRealtime() - waitStartedAt)) {
                    troubleShown = true
                    render()
                } else {
                    statusView?.text = transport.status // el estado real del transporte, en pantalla (apagado, registrando, esperando…)
                }
            }

            BtStep.TEST -> trackpad?.connected = connected
        }
    }

    private fun go(next: BtStep) {
        val previous = step
        step = next
        if (next == BtStep.PAIR && previous != BtStep.PAIR) {
            waitStartedAt = SystemClock.elapsedRealtime()
            troubleShown = false
        }
        // Con el PC conectado por Bluetooth, la app se queda en Bluetooth aunque se salga del asistente sin pulsar "Sí".
        if (next == BtStep.TEST) useBluetooth()
        render()
    }

    /** El asistente trabaja con el transporte Bluetooth directamente; aquí se guarda que es el que la app debe usar. */
    private fun useBluetooth() {
        if (AppSettings.load(this).connection != AppSettings.Connection.BLUETOOTH) {
            updateSettings { it.copy(connection = AppSettings.Connection.BLUETOOTH) }
        }
    }

    private fun keepWaiting() {
        waitStartedAt = SystemClock.elapsedRealtime()
        troubleShown = false
        render()
    }

    private fun render() {
        trackpad = null
        statusView = null
        val screen = GlassTheme.Screen(this, getString(R.string.btw_title))
        when (step) {
            BtStep.PERMISSIONS -> permissions(screen)
            BtStep.PAIR -> pair(screen)
            BtStep.TEST -> test(screen)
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
            useBluetooth() // quien empieza a emparejar por Bluetooth quiere usar Bluetooth: no se espera a la prueba final
            startActivity(Intent(BluetoothAdapter.ACTION_REQUEST_DISCOVERABLE).putExtra(BluetoothAdapter.EXTRA_DISCOVERABLE_DURATION, 180))
        })
        val pc = screen.card(getString(R.string.btw_step_pc))
        pc.addView(GlassTheme.text(this, getString(R.string.btw_on_the_pc, phoneName()), 15f))
        pc.addView(ArtView(this, Art.WINDOWS_BLUETOOTH), LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT))
        val wait = screen.card(getString(R.string.btw_step_wait))
        wait.addView(GlassTheme.text(this, getString(R.string.btw_waiting), 15f, GlassTheme.AMBER))
        statusView = GlassTheme.note(this, transport.status).also { wait.addView(it) }
        if (troubleShown) {
            wait.addView(GlassTheme.text(this, getString(R.string.btw_trouble_title), 15f, bold = true).apply { setPadding(0, (12 * density).toInt(), 0, 0) })
            wait.addView(GlassTheme.note(this, getString(R.string.btw_trouble_causes)))
            val row = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL }
            row.addView(GlassTheme.button(this, getString(R.string.btw_open_diagnostics), accent = true) {
                startActivity(Intent(this, BluetoothActivity::class.java).putExtra(BluetoothActivity.EXTRA_SHOW_DIAGNOSTICS, true))
            })
            row.addView(GlassTheme.button(this, getString(R.string.btw_keep_waiting)) { keepWaiting() })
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
            // Paso opcional: comprobar la distribución del teclado del PC (docs/spec-v7.8-paridad-bt-usb.md §3.3).
            LayoutCheck(this) {
                startActivity(Intent(this, PracticeActivity::class.java))
                finish()
            }.start()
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
