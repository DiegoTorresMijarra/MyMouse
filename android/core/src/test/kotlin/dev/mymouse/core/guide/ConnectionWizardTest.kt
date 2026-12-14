package dev.mymouse.core.guide

import dev.mymouse.core.guide.ConnectionWizard.BtStep
import dev.mymouse.core.guide.ConnectionWizard.UsbStep
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertTrue

/** Los pasos de los asistentes de conexión avanzan con hechos reales (docs/spec-v7-guia.md §2.3 y §2.5). */
class ConnectionWizardTest {
    @Test
    fun bluetoothNeedsPermissionsFirst() {
        assertEquals(BtStep.PERMISSIONS, ConnectionWizard.nextBt(BtStep.PAIR, permissionsGranted = false, connected = false))
        assertEquals(BtStep.PAIR, ConnectionWizard.nextBt(BtStep.PERMISSIONS, permissionsGranted = true, connected = false))
    }

    @Test
    fun bluetoothMovesOnWhenThePcConnects() {
        assertEquals(BtStep.PAIR, ConnectionWizard.nextBt(BtStep.PAIR, true, connected = false))
        assertEquals(BtStep.TEST, ConnectionWizard.nextBt(BtStep.PAIR, true, connected = true))
        // Un PC ya emparejado que conecta al abrir el asistente salta directo a la prueba.
        assertEquals(BtStep.TEST, ConnectionWizard.nextBt(BtStep.PERMISSIONS, true, connected = true))
    }

    @Test
    fun theBluetoothTestIsNotLostWhenTheLinkDrops() {
        assertEquals(BtStep.TEST, ConnectionWizard.nextBt(BtStep.TEST, true, connected = false))
    }

    @Test
    fun usbStepsFollowTheSystemSettings() {
        assertEquals(UsbStep.DEV_OPTIONS, ConnectionWizard.nextUsb(UsbStep.DEV_OPTIONS, false, false, false))
        assertEquals(UsbStep.USB_DEBUGGING, ConnectionWizard.nextUsb(UsbStep.DEV_OPTIONS, true, false, false))
        assertEquals(UsbStep.CONNECT, ConnectionWizard.nextUsb(UsbStep.USB_DEBUGGING, true, true, false))
        assertEquals(UsbStep.CONNECTED, ConnectionWizard.nextUsb(UsbStep.CONNECT, true, true, true))
    }

    @Test
    fun usbGoesBackWhenTheConnectionOrASettingIsLost() {
        assertEquals(UsbStep.CONNECT, ConnectionWizard.nextUsb(UsbStep.CONNECTED, true, true, false))
        assertEquals(UsbStep.USB_DEBUGGING, ConnectionWizard.nextUsb(UsbStep.CONNECT, true, false, false))
        assertEquals(UsbStep.DEV_OPTIONS, ConnectionWizard.nextUsb(UsbStep.CONNECTED, false, false, true))
    }

    @Test
    fun troubleShowsAfterAMinute() {
        assertFalse(ConnectionWizard.showTrouble(59_999))
        assertTrue(ConnectionWizard.showTrouble(60_000))
    }
}
