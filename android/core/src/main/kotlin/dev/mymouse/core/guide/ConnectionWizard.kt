package dev.mymouse.core.guide

/**
 * Qué paso toca en los asistentes de conexión (docs/spec-v7-guia.md §2.3 y §2.5). La app lee los hechos reales (permisos, ajustes del
 * sistema, estado del transporte) y esta lógica decide el paso; así el avance se puede probar sin móvil.
 */
object ConnectionWizard {
    /** Tiempo esperando la conexión antes de mostrar las causas habituales. */
    const val TROUBLE_AFTER_MS = 60_000L

    enum class BtStep { PERMISSIONS, PAIR, TEST }

    /**
     * Bluetooth: sin permisos no se puede empezar; con el PC conectado ya se puede probar el cursor, y si la conexión se pierde
     * a mitad de la prueba se vuelve a esperar. Desde la prueba no se retrocede por un fallo de lectura de los permisos.
     */
    fun nextBt(current: BtStep, permissionsGranted: Boolean, connected: Boolean): BtStep = when {
        !permissionsGranted -> BtStep.PERMISSIONS
        connected -> BtStep.TEST
        current == BtStep.TEST -> BtStep.TEST // se mantiene la prueba (el trackpad avisa de que no hay conexión)
        else -> BtStep.PAIR
    }

    enum class UsbStep { DEV_OPTIONS, USB_DEBUGGING, CONNECT, CONNECTED }

    /** USB: cada paso avanza solo al detectar su ajuste; si se desactiva uno anterior, se vuelve a él. */
    fun nextUsb(current: UsbStep, developerOptions: Boolean, usbDebugging: Boolean, connected: Boolean): UsbStep = when {
        !developerOptions -> UsbStep.DEV_OPTIONS
        !usbDebugging -> UsbStep.USB_DEBUGGING
        connected -> UsbStep.CONNECTED
        else -> UsbStep.CONNECT
    }

    fun showTrouble(waitedMs: Long): Boolean = waitedMs >= TROUBLE_AFTER_MS
}
