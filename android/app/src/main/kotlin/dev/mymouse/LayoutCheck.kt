package dev.mymouse

import android.app.Activity
import android.app.AlertDialog
import android.os.Build
import androidx.annotation.RequiresApi
import dev.mymouse.core.btactions.BtAction
import dev.mymouse.core.btactions.KeyboardLayouts

/**
 * Prueba de la distribución del teclado del PC por Bluetooth (docs/spec-v7.8-paridad-bt-usb.md §3.3): el móvil teclea
 * [KeyboardLayouts.CHECK_SAMPLE] en el PC y pregunta si se ve exactamente eso. Si no, enseña lo que se vería con cada otra distribución
 * (lo calcula `core`) y deja cambiar a la que coincide y volver a probar. Sale en el asistente de emparejado, tras «¿se mueve el
 * cursor?», y junto al ajuste de la distribución. [onDone] se llama al terminar, se haya hecho la prueba o no.
 */
@RequiresApi(Build.VERSION_CODES.P)
class LayoutCheck(private val activity: Activity, private val onDone: () -> Unit = {}) {
    private val transport = BluetoothHidTransport.shared(activity)
    private var started = false
    private var finished = false

    fun start() {
        transport.start() // mientras dure la prueba, esta pantalla también usa el Bluetooth
        started = true
        intro()
    }

    private fun intro() {
        AlertDialog.Builder(activity)
            .setTitle(R.string.lc_title)
            .setMessage(R.string.lc_intro)
            .setPositiveButton(R.string.lc_type) { _, _ -> type() }
            .setNegativeButton(R.string.lc_skip) { _, _ -> finish() }
            .setOnCancelListener { finish() }
            .show()
    }

    private fun type() {
        val layout = AppSettings.load(activity).keyboardLayout
        if (!transport.runAction(BtAction.Text(KeyboardLayouts.CHECK_SAMPLE))) {
            AlertDialog.Builder(activity)
                .setTitle(R.string.lc_title)
                .setMessage(R.string.lc_not_connected)
                .setPositiveButton(R.string.lc_retry) { _, _ -> type() }
                .setNegativeButton(R.string.cancel) { _, _ -> finish() }
                .setOnCancelListener { finish() }
                .show()
            return
        }
        AlertDialog.Builder(activity)
            .setTitle(R.string.lc_title)
            .setMessage(activity.getString(R.string.lc_question, KeyboardLayouts.checkExpected(layout)))
            .setPositiveButton(R.string.lc_yes) { _, _ ->
                AlertDialog.Builder(activity)
                    .setTitle(R.string.lc_title)
                    .setMessage(activity.getString(R.string.lc_ok, UiText.layout(activity, layout.id)))
                    .setPositiveButton(R.string.lc_done) { _, _ -> finish() }
                    .setOnCancelListener { finish() }
                    .show()
            }
            .setNegativeButton(R.string.lc_no) { _, _ -> other(layout.id) }
            .setNeutralButton(R.string.lc_type_again) { _, _ -> type() }
            .setOnCancelListener { finish() }
            .show()
    }

    /** «No, veo otra cosa»: qué se vería con cada otra distribución, para elegir la que coincide. */
    private fun other(currentId: String) {
        val alternatives = KeyboardLayouts.checkAlternatives(KeyboardLayouts.byId(currentId))
        val items = alternatives.map { (layout, seen) -> activity.getString(R.string.lc_if_you_see, seen, UiText.layout(activity, layout.id)) } +
            activity.getString(R.string.lc_something_else)
        AlertDialog.Builder(activity)
            .setTitle(R.string.lc_what_do_you_see)
            .setItems(items.map { it as CharSequence }.toTypedArray()) { _, which ->
                if (which < alternatives.size) {
                    val layout = alternatives[which].first
                    activity.updateSettings { it.copy(btKeyboardLayout = layout.id) }
                    AlertDialog.Builder(activity)
                        .setTitle(R.string.lc_title)
                        .setMessage(activity.getString(R.string.lc_switched, UiText.layout(activity, layout.id)))
                        .setPositiveButton(R.string.lc_type_again) { _, _ -> type() }
                        .setNegativeButton(R.string.lc_done) { _, _ -> finish() }
                        .setOnCancelListener { finish() }
                        .show()
                } else {
                    AlertDialog.Builder(activity)
                        .setTitle(R.string.lc_title)
                        .setMessage(R.string.lc_unknown)
                        .setPositiveButton(R.string.lc_done) { _, _ -> finish() }
                        .setOnCancelListener { finish() }
                        .show()
                }
            }
            .setNegativeButton(R.string.cancel) { _, _ -> finish() }
            .setOnCancelListener { finish() }
            .show()
    }

    private fun finish() {
        if (finished) return
        finished = true
        if (started) transport.stop()
        onDone()
    }
}
