package dev.romcon.input

import dev.romcon.net.Proto

/** What a key press on a hardware keyboard means for the PC. */
sealed interface HardwareStroke {
    /** Text to type as it is. */
    data class Type(val text: String) : HardwareStroke

    /** The key with this virtual-key code, with modifiers held. */
    data class Press(val vk: Int, val mods: Int) : HardwareStroke

    /** The key that types [char] on the PC, with modifiers held. */
    data class PressChar(val char: Char, val mods: Int) : HardwareStroke
}

/**
 * Works out what a character key on a hardware keyboard should do on the PC.
 *
 * [typed] is what the key types with Shift and Caps Lock as they are, [plain] what it types by itself, and [altGr] what it
 * types with the right Alt key, or 0 if that isn't held or does nothing for this key. [mods] are the Ctrl, Alt and Win keys
 * held ([Proto.MOD_CTRL]...). Null if the key types nothing.
 */
fun hardwareStroke(typed: Int, plain: Int, altGr: Int, mods: Int, shift: Boolean): HardwareStroke? {
    // The right Alt key is AltGr on many layouts: there, it isn't Alt but part of typing the character.
    if (altGr != 0 && mods == Proto.MOD_ALT) return HardwareStroke.Type(String(Character.toChars(altGr)))
    if (mods == 0) return if (typed == 0) null else HardwareStroke.Type(String(Character.toChars(typed)))

    // A shortcut is about the key, not what it types: Ctrl+Shift+1 is Shift and the 1 key, whatever character that makes.
    val key = if (plain != 0) plain else typed
    if (key == 0 || key > Char.MAX_VALUE.code) return null
    val held = if (shift) mods or Proto.MOD_SHIFT else mods
    return when (val c = key.toChar()) {
        in 'a'..'z', in 'A'..'Z' -> HardwareStroke.Press(Vk.letter(c), held)
        in '0'..'9' -> HardwareStroke.Press(c.code, held)
        ' ' -> HardwareStroke.Press(Vk.SPACE, held)
        else -> HardwareStroke.PressChar(c, held)
    }
}

/**
 * Dead keys, which type nothing by themselves but put an accent on the next letter. [combine] is Android's
 * KeyCharacterMap.getDeadChar: the accented letter, or 0 if there's no such letter.
 */
class DeadKeys(private val combine: (accent: Int, letter: Int) -> Int) {
    private var accent = 0

    fun press(accent: Int) {
        this.accent = accent
    }

    fun clear() {
        accent = 0
    }

    /** What typing [text] gives after any dead key: "é", or both characters if they don't go together. */
    fun apply(text: String): String {
        val pending = accent
        if (pending == 0) return text
        accent = 0
        val first = text.codePointAt(0)
        val combined = combine(pending, first)
        val rest = text.substring(Character.charCount(first))
        return if (combined != 0) String(Character.toChars(combined)) + rest else String(Character.toChars(pending)) + text
    }
}
