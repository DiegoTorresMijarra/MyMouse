package dev.mymouse

import android.app.Activity
import android.app.ActivityManager
import android.content.Context
import android.content.Intent
import android.util.Log

/**
 * El anclaje de Android ("Fijar aplicación"). Cada vez que se ancla, Android enseña su ventana de confirmación, así que
 * el anclaje se mantiene al desbloquear y solo se suelta con el botón "Soltar", al salir o al abrir otra app
 * (docs/spec-v0.md §2.1.1).
 */
object Pinning {
    private fun state(context: Context) = context.getSystemService(ActivityManager::class.java).lockTaskModeState

    /** La app está fijada, sea con confirmación o como propietaria del dispositivo. */
    fun isActive(context: Context): Boolean = state(context) != ActivityManager.LOCK_TASK_MODE_NONE

    /** Fijada con la ventana de confirmación: soltarla significa que Android volverá a preguntar. */
    fun isConfirmed(context: Context): Boolean = state(context) == ActivityManager.LOCK_TASK_MODE_PINNED

    fun start(activity: Activity) {
        if (isActive(activity)) return
        try {
            activity.startLockTask()
        } catch (e: Exception) {
            Log.w(TAG, "No se pudo fijar la app: ${e.message}")
        }
    }

    fun release(activity: Activity) {
        if (!isActive(activity)) return
        try {
            activity.stopLockTask()
        } catch (e: Exception) {
            Log.w(TAG, "No se pudo soltar la app: ${e.message}")
        }
    }

    private const val TAG = "MyMouse"
}

/** Abre una pantalla de otra app (navegador, ajustes del sistema…). Con la app fijada Android no la dejaría abrirse: se suelta antes. */
fun Activity.startOutside(intent: Intent) {
    Pinning.release(this)
    startActivity(intent)
}
