package dev.mymouse.core.guide

import dev.mymouse.core.guide.ModeComparison.Feature
import dev.mymouse.core.guide.ModeComparison.Mode
import kotlin.test.Test
import kotlin.test.assertEquals

/** La tabla «Qué tienes» de docs/spec-v7.8-paridad-bt-usb.md §3.4. */
class ModeComparisonTest {
    @Test
    fun matchesTheSpecTable() {
        assertEquals(
            listOf(true, true, false, false, false, true, true),
            ModeComparison.rows(Mode.BLUETOOTH).map { it.second },
        )
        assertEquals(
            listOf(true, true, true, true, true, false, false),
            ModeComparison.rows(Mode.USB).map { it.second },
        )
        assertEquals(Feature.entries, ModeComparison.rows(Mode.USB).map { it.first })
    }

    @Test
    fun eachModeHasSomethingTheOtherDoesNot() {
        assert(Feature.entries.any { it.bluetooth && !it.usb })
        assert(Feature.entries.any { it.usb && !it.bluetooth })
    }
}
