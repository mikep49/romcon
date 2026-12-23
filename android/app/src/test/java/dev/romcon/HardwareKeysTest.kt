package dev.romcon

import dev.romcon.input.DeadKeys
import dev.romcon.input.HardwareStroke.Press
import dev.romcon.input.HardwareStroke.PressChar
import dev.romcon.input.HardwareStroke.Type
import dev.romcon.input.hardwareStroke
import dev.romcon.net.Proto.MOD_ALT
import dev.romcon.net.Proto.MOD_CTRL
import dev.romcon.net.Proto.MOD_SHIFT
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class HardwareKeysTest {
    private fun stroke(typed: Char, plain: Char = typed, mods: Int = 0, shift: Boolean = false, altGr: Char? = null) =
        hardwareStroke(typed.code, plain.code, altGr?.code ?: 0, mods, shift)

    @Test
    fun typesTextWithoutModifiers() {
        assertEquals(Type("a"), stroke('a'))
        assertEquals(Type("A"), stroke('A', 'a', shift = true))
        assertEquals(Type("!"), stroke('!', '1', shift = true))
        assertNull(hardwareStroke(0, 0, 0, 0, false))
    }

    @Test
    fun keepsShiftInShortcuts() {
        assertEquals(Press('T'.code, MOD_CTRL), stroke('t', mods = MOD_CTRL))
        assertEquals(Press('T'.code, MOD_CTRL or MOD_SHIFT), stroke('T', 't', MOD_CTRL, shift = true))
        assertEquals(Press('1'.code, MOD_CTRL or MOD_SHIFT), stroke('!', '1', MOD_CTRL, shift = true))
        // Caps Lock isn't Shift.
        assertEquals(Press('T'.code, MOD_CTRL), stroke('T', 't', MOD_CTRL))
    }

    @Test
    fun pressesSymbolKeysInShortcuts() {
        for (c in "=-/;[") assertEquals(PressChar(c, MOD_CTRL), stroke(c, mods = MOD_CTRL))
        assertEquals(PressChar('=', MOD_CTRL or MOD_SHIFT), stroke('+', '=', MOD_CTRL, shift = true))
    }

    @Test
    fun altGrTypesItsCharacter() {
        assertEquals(Type("@"), stroke('q', mods = MOD_ALT, altGr = '@'))
        // Right Alt on a key where it does nothing is Alt, and with Ctrl it's a shortcut.
        assertEquals(Press('F'.code, MOD_ALT), stroke('f', mods = MOD_ALT))
        assertEquals(Press('Q'.code, MOD_CTRL or MOD_ALT), stroke('q', mods = MOD_CTRL or MOD_ALT, altGr = '@'))
    }

    @Test
    fun deadKeysAccentTheNextLetter() {
        val dead = DeadKeys { accent, letter -> if (accent == '´'.code && letter == 'e'.code) 'é'.code else 0 }
        assertEquals("e", dead.apply("e"))
        dead.press('´'.code)
        assertEquals("é", dead.apply("e"))
        assertEquals("e", dead.apply("e"))
        dead.press('´'.code)
        assertEquals("´x", dead.apply("x"))
        dead.press('´'.code)
        dead.clear()
        assertEquals("e", dead.apply("e"))
    }
}
