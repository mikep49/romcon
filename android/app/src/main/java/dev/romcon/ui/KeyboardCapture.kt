package dev.romcon.ui

import android.content.Context
import android.text.InputType
import android.view.KeyCharacterMap
import android.view.KeyEvent
import android.view.View
import android.view.inputmethod.BaseInputConnection
import android.view.inputmethod.EditorInfo
import android.view.inputmethod.InputConnection
import android.view.inputmethod.InputMethodManager
import androidx.compose.foundation.layout.size
import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.unit.dp
import androidx.compose.ui.viewinterop.AndroidView
import dev.romcon.input.DeadKeys
import dev.romcon.input.HardwareStroke
import dev.romcon.input.Vk
import dev.romcon.input.hardwareStroke
import dev.romcon.input.nonPrintingVk
import dev.romcon.net.Proto

/** Where captured keystrokes go. [mods] are modifiers held on a hardware keyboard. */
interface KeySink {
    fun onText(text: String)
    fun onKey(vk: Int, mods: Int)

    /** The key that types [char] on the PC, with [mods] held. */
    fun onCharKey(char: Char, mods: Int)
}

/**
 * An invisible view that the soft keyboard types into. It never keeps text: whatever the keyboard commits
 * is forwarded and cleared, and deletions beyond the local buffer become Backspace on the PC. Suggestions and
 * autocorrect are off (visible-password mode), since the phone can't see what's on the PC's screen.
 */
class KeyboardCaptureView(context: Context) : View(context) {
    var sink: KeySink? = null

    /** Close the soft keyboard once its Enter key is pressed. A hardware keyboard's Enter never closes it. */
    var hideOnEnter = false

    private val deadKeys = DeadKeys(KeyCharacterMap::getDeadChar)

    init {
        isFocusable = true
        isFocusableInTouchMode = true
    }

    override fun onCheckIsTextEditor() = true

    override fun onCreateInputConnection(outAttrs: EditorInfo): InputConnection {
        outAttrs.inputType = InputType.TYPE_CLASS_TEXT or
            InputType.TYPE_TEXT_VARIATION_VISIBLE_PASSWORD or
            InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS
        outAttrs.imeOptions = EditorInfo.IME_FLAG_NO_FULLSCREEN or
            EditorInfo.IME_FLAG_NO_EXTRACT_UI or
            EditorInfo.IME_FLAG_NO_PERSONALIZED_LEARNING or
            EditorInfo.IME_ACTION_NONE
        return Connection()
    }

    private inner class Connection : BaseInputConnection(this, true) {
        override fun commitText(text: CharSequence?, newCursorPosition: Int): Boolean {
            super.commitText(text, newCursorPosition)
            flush()
            if (text?.endsWith('\n') == true) enterPressed() // some keyboards type Enter as a line break
            return true
        }

        // Keys the soft keyboard sends as key events, Enter among them, still go to onKeyDown; this only notices them.
        override fun sendKeyEvent(event: KeyEvent): Boolean {
            val sent = super.sendKeyEvent(event)
            val enter = event.keyCode == KeyEvent.KEYCODE_ENTER || event.keyCode == KeyEvent.KEYCODE_NUMPAD_ENTER
            if (enter && event.action == KeyEvent.ACTION_UP) enterPressed()
            return sent
        }

        override fun finishComposingText(): Boolean {
            super.finishComposingText()
            flush()
            return true
        }

        override fun deleteSurroundingText(beforeLength: Int, afterLength: Int): Boolean {
            // Characters still being composed live here; anything before them is already on the PC.
            val local = editable?.length ?: 0
            repeat((beforeLength - local).coerceAtLeast(0)) { sink?.onKey(Vk.BACK, 0) }
            repeat(afterLength) { sink?.onKey(Vk.DELETE, 0) }
            return super.deleteSurroundingText(minOf(beforeLength, local), 0)
        }

        override fun performEditorAction(actionCode: Int): Boolean {
            sink?.onKey(Vk.ENTER, 0)
            enterPressed()
            return true
        }

        private fun enterPressed() {
            // Posted so the Enter itself is handled before the keyboard goes.
            if (hideOnEnter) post { hideKeyboard() }
        }

        private fun flush() {
            val e = editable ?: return
            if (e.isEmpty()) return
            val text = e.toString()
            e.clear()
            sink?.onText(text)
        }
    }

    fun hideKeyboard() {
        context.getSystemService(InputMethodManager::class.java)?.hideSoftInputFromWindow(windowToken, 0)
    }

    override fun onKeyDown(keyCode: Int, event: KeyEvent): Boolean = handleKey(event) || super.onKeyDown(keyCode, event)

    private fun handleKey(event: KeyEvent): Boolean {
        val sink = sink ?: return false
        if (event.isSystem && event.keyCode != KeyEvent.KEYCODE_MENU) return false // volume, back, home...
        var mods = 0
        if (event.isCtrlPressed) mods = mods or Proto.MOD_CTRL
        if (event.isAltPressed) mods = mods or Proto.MOD_ALT
        if (event.isMetaPressed) mods = mods or Proto.MOD_WIN

        nonPrintingVk(event.keyCode)?.let { vk ->
            deadKeys.clear()
            if (event.isShiftPressed) mods = mods or Proto.MOD_SHIFT
            sink.onKey(vk, mods)
            return true
        }
        val shiftAndCaps = event.metaState and (KeyEvent.META_SHIFT_MASK or KeyEvent.META_CAPS_LOCK_ON)
        val typed = event.getUnicodeChar(shiftAndCaps)
        if (mods == 0 && isDead(typed)) {
            deadKeys.press(typed and KeyCharacterMap.COMBINING_ACCENT_MASK)
            return true
        }
        val stroke = hardwareStroke(
            typed = if (isDead(typed)) 0 else typed,
            plain = event.getUnicodeChar(0).let { if (isDead(it)) it and KeyCharacterMap.COMBINING_ACCENT_MASK else it },
            altGr = altGrChar(event, shiftAndCaps, typed),
            mods = mods,
            shift = event.isShiftPressed,
        ) ?: return false
        when (stroke) {
            is HardwareStroke.Type -> sink.onText(deadKeys.apply(stroke.text))
            is HardwareStroke.Press -> sink.onKey(stroke.vk, stroke.mods)
            is HardwareStroke.PressChar -> sink.onCharKey(stroke.char, stroke.mods)
        }
        if (stroke !is HardwareStroke.Type) deadKeys.clear()
        return true
    }

    /**
     * What the key types with the right Alt key held, or 0 if that's just Alt on this keyboard. It's AltGr only on layouts that
     * tell the two Alt keys apart: Android's basic US one has a few characters, such as ß on S, on either.
     */
    private fun altGrChar(event: KeyEvent, shiftAndCaps: Int, typed: Int): Int {
        if (event.metaState and KeyEvent.META_ALT_RIGHT_ON == 0) return 0
        val right = event.getUnicodeChar(shiftAndCaps or KeyEvent.META_ALT_ON or KeyEvent.META_ALT_RIGHT_ON)
        val left = event.getUnicodeChar(shiftAndCaps or KeyEvent.META_ALT_ON or KeyEvent.META_ALT_LEFT_ON)
        return if (right == left || right == typed || isDead(right)) 0 else right
    }

    private fun isDead(char: Int) = char and KeyCharacterMap.COMBINING_ACCENT != 0
}

class KeyboardController {
    internal var view: KeyboardCaptureView? = null

    fun show() {
        val v = view ?: return
        v.requestFocus()
        v.post {
            val imm = v.context.getSystemService(InputMethodManager::class.java)
            imm?.restartInput(v)
            imm?.showSoftInput(v, 0)
        }
    }

    fun hide() {
        view?.hideKeyboard()
    }
}

@Composable
fun KeyboardCapture(controller: KeyboardController, sink: KeySink, hideOnEnter: Boolean) {
    val holder = remember { controller }
    AndroidView(
        factory = { ctx -> KeyboardCaptureView(ctx).also { holder.view = it } },
        update = {
            it.sink = sink
            it.hideOnEnter = hideOnEnter
        },
        onRelease = { holder.view = null },
        modifier = Modifier
            .size(1.dp)
            .alpha(0f),
    )
}
