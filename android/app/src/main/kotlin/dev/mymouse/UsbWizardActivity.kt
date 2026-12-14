package dev.mymouse

import android.app.Activity
import android.content.Intent
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.os.SystemClock
import android.provider.Settings
import android.view.ViewGroup
import android.widget.LinearLayout
import dev.mymouse.core.guide.ConnectionWizard
import dev.mymouse.core.guide.ConnectionWizard.UsbStep
import dev.mymouse.core.protocol.Protocol

/**
 * Cable USB, paso a paso (docs/spec-v7-guia.md §2.5): opciones de desarrollador, depuración USB y conectar el cable con la app del PC
 * abierta. Los dos primeros pasos se dan por buenos solos al detectar el ajuste (`Settings.Global`); el último espera a que la conexión
 * con el PC esté lista. Las ilustraciones son genéricas, sin capturas de una marca.
 */
class UsbWizardActivity : Activity() {

    private var step = UsbStep.DEV_OPTIONS
    private var connectStartedAt = 0L
    private var troubleShown = false
    private var connection: HostConnection? = null
    @Volatile private var connected = false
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
        step = firstPendingStep()
        connectStartedAt = SystemClock.elapsedRealtime() // si ya está todo activado se empieza en "conectar": la espera cuenta desde ahora
        render()
    }

    override fun onResume() {
        super.onResume()
        if (step == UsbStep.CONNECT || step == UsbStep.CONNECTED) startConnection() // se paró al pausar
        check()
        ui.post(tick)
    }

    override fun onPause() {
        ui.removeCallbacks(tick)
        stopConnection()
        super.onPause()
    }

    private fun developerOptionsOn() = Settings.Global.getInt(contentResolver, Settings.Global.DEVELOPMENT_SETTINGS_ENABLED, 0) == 1
    private fun usbDebuggingOn() = Settings.Global.getInt(contentResolver, Settings.Global.ADB_ENABLED, 0) == 1

    private fun firstPendingStep() = ConnectionWizard.nextUsb(UsbStep.DEV_OPTIONS, developerOptionsOn(), usbDebuggingOn(), connected = false)

    /** Cada segundo: si el ajuste del paso ya está activado, se pasa al siguiente; en el último, se mira la conexión con el PC. */
    private fun check() {
        if (isFinishing) return
        // El paso lo decide `core` con los hechos reales: ajustes del sistema y conexión con la app del PC.
        val next = ConnectionWizard.nextUsb(step, developerOptionsOn(), usbDebuggingOn(), connected)
        if (next != step) {
            step = next
            if (next == UsbStep.CONNECT) {
                connectStartedAt = SystemClock.elapsedRealtime()
                troubleShown = false
            }
            if (next == UsbStep.CONNECTED) useUsb() // con el PC conectado por cable, la app se queda en USB aunque se salga del asistente
            render()
            return
        }
        if (step == UsbStep.CONNECT && !troubleShown && ConnectionWizard.showTrouble(SystemClock.elapsedRealtime() - connectStartedAt)) {
            troubleShown = true
            render()
        }
    }

    private fun startConnection() {
        if (connection != null) return
        connection = HostConnection(port = Protocol.DEFAULT_PORT, appVersion = Flavor.updates.versionText(this)).also {
            it.onConnectionChanged = { ok -> connected = ok; runOnUiThread { check() } }
            it.start()
        }
    }

    private fun stopConnection() {
        connection?.stop()
        connection = null
        connected = false
    }

    private fun render() {
        val screen = GlassTheme.Screen(this, getString(R.string.usb_title))
        when (step) {
            UsbStep.DEV_OPTIONS -> {
                val card = screen.card(getString(R.string.usb_step_dev))
                card.addView(GlassTheme.text(this, getString(R.string.usb_dev_text), 15f))
                card.addView(ArtView(this, Art.DEV_OPTIONS), LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT))
                card.addView(GlassTheme.button(this, getString(R.string.usb_open_about), accent = true) {
                    open(Settings.ACTION_DEVICE_INFO_SETTINGS)
                })
                card.addView(GlassTheme.note(this, getString(R.string.usb_auto_next)))
            }

            UsbStep.USB_DEBUGGING -> {
                val card = screen.card(getString(R.string.usb_step_debug))
                card.addView(GlassTheme.text(this, getString(R.string.usb_debug_text), 15f))
                card.addView(ArtView(this, Art.USB_DEBUGGING), LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT))
                card.addView(GlassTheme.button(this, getString(R.string.usb_open_developer), accent = true) {
                    open(Settings.ACTION_APPLICATION_DEVELOPMENT_SETTINGS)
                })
                card.addView(GlassTheme.note(this, getString(R.string.usb_auto_next)))
                card.addView(GlassTheme.note(this, getString(R.string.usb_brand_note)))
            }

            UsbStep.CONNECT, UsbStep.CONNECTED -> {
                startConnection()
                val card = screen.card(getString(R.string.usb_step_connect))
                card.addView(GlassTheme.text(this, getString(R.string.usb_connect_text), 15f))
                card.addView(ArtView(this, Art.USB_CABLE), LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT))
                if (step == UsbStep.CONNECTED) {
                    card.addView(GlassTheme.text(this, getString(R.string.usb_connected), 16f, GlassTheme.GREEN, bold = true))
                    card.addView(GlassTheme.button(this, getString(R.string.usb_to_practice), accent = true) { finishWith(practice = true) })
                    card.addView(GlassTheme.button(this, getString(R.string.usb_to_trackpad)) { finishWith(practice = false) })
                } else {
                    card.addView(GlassTheme.text(this, getString(R.string.usb_waiting), 15f, GlassTheme.AMBER))
                }
                if (troubleShown && step == UsbStep.CONNECT) {
                    val trouble = screen.card(getString(R.string.usb_trouble_title))
                    trouble.addView(GlassTheme.note(this, getString(R.string.usb_trouble_causes)))
                    trouble.addView(GlassTheme.button(this, getString(R.string.btw_keep_waiting)) {
                        connectStartedAt = SystemClock.elapsedRealtime()
                        troubleShown = false
                        render()
                    })
                }
            }
        }
        screen.setContentView()
    }

    private fun open(action: String) {
        try {
            startActivity(Intent(action))
        } catch (e: Exception) {
            // Algún fabricante no tiene esa pantalla: se abren los ajustes generales.
            try {
                startActivity(Intent(Settings.ACTION_SETTINGS))
            } catch (_: Exception) {
            }
        }
    }

    private fun useUsb() {
        if (AppSettings.load(this).connection != AppSettings.Connection.USB) {
            updateSettings { it.copy(connection = AppSettings.Connection.USB) }
        }
    }

    private fun finishWith(practice: Boolean) {
        updateSettings { it.copy(connection = AppSettings.Connection.USB) }
        startActivity(Intent(this, if (practice) PracticeActivity::class.java else MainActivity::class.java))
        finish()
    }
}
