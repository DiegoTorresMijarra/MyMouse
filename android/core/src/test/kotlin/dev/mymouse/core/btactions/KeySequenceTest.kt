package dev.mymouse.core.btactions

import dev.mymouse.core.hid.HidKeys
import dev.mymouse.core.hid.HidMapper
import dev.mymouse.core.hid.HidReport
import dev.mymouse.core.json.MiniJson
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFailsWith
import kotlin.test.assertNull

/** Secuencias de atajos y atajos predefinidos (docs/spec-v7.8-paridad-bt-usb.md §3.1 y §3.2). */
class KeySequenceTest {
    private val ctrlK = BtAction.Keys(HidKeys.MOD_CTRL, 0x0E)
    private val ctrlC = BtAction.Keys(HidKeys.MOD_CTRL, 0x06)

    @Test
    fun parsesSequencesWithCommas() {
        assertEquals(BtAction.KeySequence(listOf(ctrlK, ctrlC)), BtActions.parseShortcut("Ctrl+K, Ctrl+C"))
        assertEquals(BtAction.KeySequence(listOf(ctrlK, ctrlC)), BtActions.parseShortcut("ctrl+k,ctrl+c"))
        // Una sola combinación sigue siendo un atajo normal.
        assertEquals(ctrlK, BtActions.parseShortcut("Ctrl+K"))
    }

    @Test
    fun rejectsTooManyOrEmptyChords() {
        for (bad in listOf("Ctrl+K,", ", Ctrl+C", "Ctrl+K,,Ctrl+C", "A, B, C, D, E", "Ctrl+K, Ñ")) {
            assertFailsWith<IllegalArgumentException>(bad) { BtActions.parseShortcut(bad) }
        }
        assertEquals(4, (BtActions.parseShortcut("A, B, C, D") as BtAction.KeySequence).chords.size)
        assertFailsWith<IllegalArgumentException> { BtAction.KeySequence(listOf(ctrlK)) }
        assertFailsWith<IllegalArgumentException> { BtAction.KeySequence(listOf(ctrlK, BtAction.Keys(0, 0))) }
    }

    @Test
    fun readsAndWritesTheFile() {
        val seq = BtAction.KeySequence(listOf(ctrlK, ctrlC))
        val json = BtActions.toJson(seq)
        assertEquals(mapOf("type" to "keys", "keys" to "Ctrl+K, Ctrl+C"), json)
        assertEquals(seq, BtActions.fromJson(MiniJson.parse(MiniJson.write(json))))
        // Los ficheros de antes (una combinación) se leen igual.
        assertEquals(ctrlK, BtActions.fromJson(MiniJson.parse("""{"type":"keys","keys":"Ctrl+K"}""")))
        assertEquals("Ctrl+K, Ctrl+C", BtActions.logText(seq))
    }

    @Test
    fun chordsAndShortcutsGoBothWays() {
        val seq = BtAction.KeySequence(listOf(ctrlK, ctrlC))
        assertEquals(listOf(ctrlK, ctrlC), BtActions.chordsOf(seq))
        assertEquals(listOf(ctrlK), BtActions.chordsOf(ctrlK))
        assertEquals(seq, BtActions.shortcutOf(listOf(ctrlK, ctrlC)))
        assertEquals(ctrlK, BtActions.shortcutOf(listOf(ctrlK)))
        assertNull(BtActions.shortcutOf(emptyList()))
    }

    @Test
    fun sendsEachChordInOrderAsItsOwnBurst() {
        val m = HidMapper()
        fun key(modifiers: Int, code: Int = 0) = HidReport(2, byteArrayOf(modifiers.toByte(), 0, code.toByte(), 0, 0, 0, 0, 0))
        val seq = BtAction.KeySequence(listOf(ctrlK, ctrlC))
        val bursts = m.actionBursts(seq, KeyboardLayouts.ES)
        assertEquals(listOf(listOf(key(0x01, 0x0E), key(0)), listOf(key(0x01, 0x06), key(0))), bursts)
        assertEquals(bursts.flatten(), m.action(seq, KeyboardLayouts.ES))
        // Lo demás sale en una sola tanda.
        assertEquals(1, m.actionBursts(ctrlK, KeyboardLayouts.ES).size)
    }

    @Test
    fun presetsAreKnownShortcuts() {
        val ids = BtActions.PRESETS.map { it.id }
        assertEquals(listOf("lock", "desktop", "screenshot", "explorer", "close", "copy", "paste", "undo"), ids)
        assertEquals("lock", BtActions.presetOf(BtActions.parseKeys("Win+L"))?.id)
        assertEquals("close", BtActions.presetOf(BtActions.parseKeys("Alt+F4"))?.id)
        assertNull(BtActions.presetOf(BtActions.parseKeys("Ctrl+Y")))
        assertNull(BtActions.presetOf(BtAction.KeySequence(listOf(ctrlK, ctrlC))))
    }
}
