// SPDX-License-Identifier: GPL-3.0-only
package com.limelight

import android.view.KeyEvent.*
import com.limelight.binding.input.advance_setting.*
import com.limelight.utils.KeyCodeMapper
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

/**
 * Check the upstream data accessed by index in DockWinKeyboard.rebuild().
 * These are JVM contract checks. Key presses and view sizing need a device.
 */
class DockControlKeyboardTest {
    private val standard = KeyboardRows.rows(KeyboardTier.STANDARD).map { it.keys }
    private val pocket = KeyboardRows.rows(KeyboardTier.POCKET).map { it.keys }
    private val studio = KeyboardRows.rows(KeyboardTier.STUDIO).map { it.keys }
    private val nav = KeyboardPageLayouts.spec(KeyboardPage.NAV, KeyboardTier.STANDARD)
        .blocks.filterIsInstance<KeyboardBlockSpec.Rows>().single().rows.map { it.keys }

    private fun List<KeySpec>.codes() = map { it.code }

    @Test fun widthBoundariesSelectTheExpectedRows() {
        assertEquals(KeyboardTier.POCKET, KeyboardGeometry.tierFor(599.9f))
        assertEquals(KeyboardTier.STANDARD, KeyboardGeometry.tierFor(600f))
        assertEquals(KeyboardTier.STANDARD, KeyboardGeometry.tierFor(899.9f))
        assertEquals(KeyboardTier.STUDIO, KeyboardGeometry.tierFor(900f))
        assertEquals(4, pocket.size)
        for (rows in listOf(standard, studio)) {
            assertEquals(5, rows.size)
            rows.forEach { row ->
                assertEquals(15f, row.fold(0f) { units, key -> units + key.weight }, .001f)
            }
        }
    }

    @Test fun windowsChordKeysStayDistinctFromAndroidHomeAndMenu() {
        // The pocket header also takes these three keys from the standard bottom row.
        for (rows in listOf(standard, studio)) {
            val modifiers = rows.last().take(3)
            assertEquals(listOf(KEYCODE_CTRL_LEFT, KEYCODE_META_LEFT, KEYCODE_ALT_LEFT), modifiers.codes())
            assertTrue(modifiers.all { it.isModifier })
            assertEquals(listOf("0xA2", "0x5B", "0xA4"),
                modifiers.map { KeyCodeMapper.getWindowsKeyCode(it.code) })
            assertEquals("Win", modifiers[1].label)
            assertEquals(KEYCODE_TAB, rows[1].first().code)
            assertEquals(KEYCODE_CAPS_LOCK, rows[2].first().code)
            assertEquals(KEYCODE_SHIFT_LEFT, rows[3].first().code)
            assertTrue(rows[3].first().isModifier)
            val codes = rows.flatten().codes()
            // Printable partners for Win+E, Ctrl+F and the dock's Ctrl+Alt+Q.
            assertTrue(codes.containsAll(listOf(KEYCODE_E, KEYCODE_F, KEYCODE_Q)))
        }
    }

    @Test fun functionStripSplitsIntoTwoOrderedPocketRowsWithDeleteOutside() {
        val functions = nav[0]
        assertEquals(KEYCODE_ESCAPE, functions.first().code)
        assertEquals(KEYCODE_FORWARD_DEL, functions.last().code)
        val halves = functions.subList(1, 7) + functions.subList(7, 13)
        assertEquals(functions.drop(1).dropLast(1), halves)
        assertEquals((KEYCODE_F1..KEYCODE_F12).toList(), halves.codes())
        assertEquals((1..12).map { "F" + it }, halves.map { it.label })
        assertEquals("0x73", KeyCodeMapper.getWindowsKeyCode(halves[3].code)) // Alt+F4
        assertEquals("0x7A", KeyCodeMapper.getWindowsKeyCode(halves[10].code)) // Dock toolbar
        assertTrue(halves.none { it.isPageKey || it.isModifier })
    }

    @Test fun narrowNavigationAndEditSlicesKeepTheSameTargets() {
        assertEquals(listOf(KEYCODE_SYSRQ, KEYCODE_SCROLL_LOCK, KEYCODE_BREAK, KEYCODE_INSERT),
            nav[1].take(4).codes())
        assertEquals(listOf(KEYCODE_MOVE_HOME, KEYCODE_MOVE_END, KEYCODE_PAGE_UP, KEYCODE_PAGE_DOWN),
            nav[1].subList(4, 8).codes())
        assertEquals(KEYCODE_MENU, nav[1][8].code)
        assertEquals(listOf(KEYCODE_DPAD_LEFT, KEYCODE_DPAD_UP, KEYCODE_DPAD_DOWN, KEYCODE_DPAD_RIGHT),
            nav[2].take(4).codes())
    }

    @Test fun pocketLettersAndSymbolsSwitchRemainAvailableAlongsideSpace() {
        val letters = pocket.take(3).flatten().codes().filter { it in KEYCODE_A..KEYCODE_Z }
        assertEquals((KEYCODE_A..KEYCODE_Z).toList(), letters.sorted())
        assertEquals(KEYCODE_DEL, pocket[1].last().code)
        assertEquals(KEYCODE_SHIFT_LEFT, pocket[2].first().code)
        assertEquals(KEYCODE_ENTER, pocket[2].last().code)
        assertEquals(KeyboardPage.NUM, pocket[3].first().page)
        assertEquals(listOf(KEYCODE_SPACE, KEYCODE_COMMA, KEYCODE_PERIOD),
            pocket[3].subList(2, 5).codes())
    }

    @Test fun symbolPageSlicesCoverUsPunctuationAndShiftedDigits() {
        val digits = standard[0].subList(1, 11)
        assertEquals((KEYCODE_1..KEYCODE_9).toList() + KEYCODE_0, digits.codes())
        assertEquals("!@#$%^&*()", digits.joinToString("") { requireNotNull(it.secondary) })
        val punctuation = listOf(standard[0].first()) + standard[0].subList(11, 13) +
            standard[1].takeLast(3) + standard[2].takeLast(3).take(2) + standard[3].subList(8, 11)
        assertEquals(listOf(KEYCODE_GRAVE, KEYCODE_MINUS, KEYCODE_EQUALS,
            KEYCODE_LEFT_BRACKET, KEYCODE_RIGHT_BRACKET, KEYCODE_BACKSLASH,
            KEYCODE_SEMICOLON, KEYCODE_APOSTROPHE, KEYCODE_COMMA, KEYCODE_PERIOD, KEYCODE_SLASH),
            punctuation.codes())
        assertTrue(punctuation.all { it.secondary?.length == 1 })
        assertEquals(KEYCODE_DEL, standard[0].last().code)
        assertEquals(KEYCODE_ENTER, standard[2].last().code)
    }

    @Test fun tabletArrowsKeepUpAboveDownAndRightShiftSeparate() {
        assertEquals(KEYCODE_SHIFT_RIGHT, standard[3][11].code)
        assertTrue(standard[3][11].isModifier)
        assertEquals(KEYCODE_DPAD_UP, standard[3].last().code)
        assertEquals(listOf(KEYCODE_DPAD_LEFT, KEYCODE_DPAD_DOWN, KEYCODE_DPAD_RIGHT),
            standard.last().takeLast(3).codes())
        val side = nav[1].take(3) + KeyboardRows.navCells().drop(3)
        assertEquals(studio.size * 3, side.size)
        assertEquals(listOf(KEYCODE_INSERT, KEYCODE_MOVE_HOME, KEYCODE_PAGE_UP,
            KEYCODE_FORWARD_DEL, KEYCODE_MOVE_END, KEYCODE_PAGE_DOWN), side.subList(3, 9).map { it?.code })
        assertEquals(listOf(null, KEYCODE_DPAD_UP, null, KEYCODE_DPAD_LEFT, KEYCODE_DPAD_DOWN,
            KEYCODE_DPAD_RIGHT), side.subList(9, 15).map { it?.code })
    }
}
