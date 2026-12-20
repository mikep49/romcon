package dev.romcon.ui

import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.expandVertically
import androidx.compose.animation.shrinkVertically
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.gestures.awaitEachGesture
import androidx.compose.foundation.gestures.awaitFirstDown
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.RowScope
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.KeyboardReturn
import androidx.compose.material.icons.automirrored.filled.VolumeDown
import androidx.compose.material.icons.automirrored.filled.VolumeOff
import androidx.compose.material.icons.automirrored.filled.VolumeUp
import androidx.compose.material.icons.filled.Bolt
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.ContentCopy
import androidx.compose.material.icons.filled.ContentPaste
import androidx.compose.material.icons.filled.DesktopWindows
import androidx.compose.material.icons.filled.Dialpad
import androidx.compose.material.icons.filled.Folder
import androidx.compose.material.icons.filled.FolderOpen
import androidx.compose.material.icons.filled.Keyboard
import androidx.compose.material.icons.filled.KeyboardHide
import androidx.compose.material.icons.filled.Layers
import androidx.compose.material.icons.filled.Mouse
import androidx.compose.material.icons.filled.MusicNote
import androidx.compose.material.icons.filled.PlayArrow
import androidx.compose.material.icons.filled.SwapHoriz
import androidx.compose.material.icons.filled.TextFields
import androidx.compose.material.icons.filled.Window
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.onClick
import androidx.compose.ui.semantics.role
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.semantics.stateDescription
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import dev.romcon.data.BarButton
import dev.romcon.data.BarItem
import dev.romcon.data.CustomShortcut
import dev.romcon.net.Proto

val BarButton.icon: ImageVector
    get() = when (this) {
        BarButton.KEYBOARD -> Icons.Filled.Keyboard
        BarButton.WINDOWS -> Icons.Filled.Window
        BarButton.SHORTCUTS -> Icons.Filled.Bolt
        BarButton.FOLDER -> Icons.Filled.Folder
        BarButton.KEYS -> Icons.Filled.Dialpad
        BarButton.MEDIA -> Icons.Filled.MusicNote
        BarButton.SEND_TEXT -> Icons.Filled.TextFields
        BarButton.SWITCH_APP -> Icons.Filled.SwapHoriz
        BarButton.TASK_VIEW -> Icons.Filled.Layers
        BarButton.DESKTOP -> Icons.Filled.DesktopWindows
        BarButton.ESC -> Icons.Filled.Close
        BarButton.ENTER -> Icons.AutoMirrored.Filled.KeyboardReturn
        BarButton.COPY -> Icons.Filled.ContentCopy
        BarButton.PASTE -> Icons.Filled.ContentPaste
        BarButton.PLAY_PAUSE -> Icons.Filled.PlayArrow
        BarButton.VOLUME_DOWN -> Icons.AutoMirrored.Filled.VolumeDown
        BarButton.VOLUME_UP -> Icons.AutoMirrored.Filled.VolumeUp
        BarButton.MUTE -> Icons.AutoMirrored.Filled.VolumeOff
        BarButton.LEFT_CLICK, BarButton.RIGHT_CLICK, BarButton.MIDDLE_CLICK -> Icons.Filled.Mouse
    }

/** The mouse button a bar button holds down while it's touched, if it is one. */
private val BarButton.mouseButton: Int?
    get() = when (this) {
        BarButton.LEFT_CLICK -> Proto.BUTTON_LEFT
        BarButton.RIGHT_CLICK -> Proto.BUTTON_RIGHT
        BarButton.MIDDLE_CLICK -> Proto.BUTTON_MIDDLE
        else -> null
    }

/** Held down, these fire again and again, like a held key. */
private val BarButton.repeats: Boolean
    get() = this == BarButton.VOLUME_DOWN || this == BarButton.VOLUME_UP

/**
 * The row of buttons under the trackpad; which ones, and in what order, is chosen in Settings.
 * [onPress] fires for a tap (and for each repeat of a held volume button); [onMouse] mirrors the finger on a mouse button.
 * [onShortcut] fires for a tap on one of the user's own shortcuts, looked up in [shortcuts]; the one whose id is
 * [running] is partway through its hotkeys, and a tap on it stops it.
 * While [folderOpen], the buttons in [folder] show in a tray above the bar and work just like the bar's own;
 * [onFillFolder] is for choosing some when there are none.
 */
@Composable
fun BottomBar(
    items: List<BarItem>,
    folder: List<BarItem>,
    folderOpen: Boolean,
    shortcuts: List<CustomShortcut>,
    running: String?,
    selected: (BarButton) -> Boolean,
    onPress: (BarButton) -> Unit,
    onShortcut: (CustomShortcut) -> Unit,
    onMouse: (button: Int, down: Boolean) -> Unit,
    onFillFolder: () -> Unit,
    modifier: Modifier = Modifier,
) {
    val slot: @Composable RowScope.(BarItem) -> Unit = { item ->
        val cell = Modifier.weight(1f).clip(RoundedCornerShape(14.dp))
        when (item) {
            is BarItem.Builtin -> BuiltinBarItem(item.button, cell, selected(item.button), onPress, onMouse)
            is BarItem.Custom -> shortcuts.firstOrNull { it.id == item.id }?.let { shortcut ->
                val on = shortcut.id == running
                BarCell(
                    label = shortcut.title,
                    description = shortcut.title,
                    highlighted = on,
                    modifier = cell
                        .background(if (on) MaterialTheme.colorScheme.primaryContainer else Color.Transparent)
                        .semantics { if (on) stateDescription = "Running" }
                        .clickable(role = Role.Button, onClickLabel = if (on) "Stop" else null) { onShortcut(shortcut) },
                ) { color -> ShortcutGlyph(shortcut, color) }
            }
        }
    }

    Column(modifier.fillMaxWidth()) {
        AnimatedVisibility(visible = folderOpen, enter = expandVertically(), exit = shrinkVertically()) {
            FolderTray(folder, slot, onFillFolder)
        }
        Row(Modifier.fillMaxWidth().padding(horizontal = 8.dp, vertical = 6.dp)) {
            items.forEach { item ->
                // Keyed, so a finger resting on one button isn't handed to another when the bar is rearranged.
                key(item) { slot(item) }
            }
        }
    }
}

/**
 * The folder's buttons, in rows as wide as a full bar, so each is the size of a button on one and a full bar's
 * columns line up with the tray's.
 */
@Composable
private fun FolderTray(items: List<BarItem>, slot: @Composable RowScope.(BarItem) -> Unit, onFill: () -> Unit) {
    Surface(
        shape = RoundedCornerShape(18.dp),
        color = MaterialTheme.colorScheme.surfaceContainerHigh,
        modifier = Modifier.fillMaxWidth().padding(start = 8.dp, end = 8.dp, top = 8.dp),
    ) {
        if (items.isEmpty()) {
            Column(Modifier.fillMaxWidth().padding(top = 14.dp, bottom = 4.dp), horizontalAlignment = Alignment.CenterHorizontally) {
                Text("Nothing in the folder yet", style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
                TextButton(onClick = onFill) { Text("Choose buttons") }
            }
        } else {
            Column(Modifier.padding(vertical = 4.dp)) {
                items.chunked(BarItem.MAX).forEach { row ->
                    Row(Modifier.fillMaxWidth()) {
                        row.forEach { item -> key(item) { slot(item) } }
                        repeat(BarItem.MAX - row.size) { Spacer(Modifier.weight(1f)) }
                    }
                }
            }
        }
    }
}

@Composable
private fun BuiltinBarItem(
    button: BarButton,
    modifier: Modifier,
    on: Boolean,
    onPress: (BarButton) -> Unit,
    onMouse: (button: Int, down: Boolean) -> Unit,
) {
    val mouse = button.mouseButton
    when {
        mouse != null -> HeldBarItem(button, modifier, repeat = false) { down -> onMouse(mouse, down) }
        button.repeats -> HeldBarItem(button, modifier, repeat = true) { down -> if (down) onPress(button) }
        else -> BarCell(
            button = button,
            icon = when {
                !on -> button.icon
                button == BarButton.KEYBOARD -> Icons.Filled.KeyboardHide
                button == BarButton.FOLDER -> Icons.Filled.FolderOpen
                else -> button.icon
            },
            highlighted = on,
            modifier = modifier.clickable(role = Role.Button) { onPress(button) },
        )
    }
}

@Composable
private fun BarCell(button: BarButton, icon: ImageVector, highlighted: Boolean, modifier: Modifier) {
    // Screen readers get the full name: "Volume down" rather than "Vol −".
    BarCell(button.label, button.title, highlighted, modifier) { color -> Icon(icon, contentDescription = null, tint = color) }
}

@Composable
private fun BarCell(label: String, description: String, highlighted: Boolean, modifier: Modifier, icon: @Composable (Color) -> Unit) {
    val color = if (highlighted) MaterialTheme.colorScheme.primary else MaterialTheme.colorScheme.onSurfaceVariant
    Column(modifier.padding(horizontal = 2.dp, vertical = 6.dp), horizontalAlignment = Alignment.CenterHorizontally) {
        icon(color)
        Text(
            label,
            style = MaterialTheme.typography.labelSmall,
            color = color,
            maxLines = 1,
            overflow = TextOverflow.Ellipsis,
            modifier = Modifier.semantics { contentDescription = description },
        )
    }
}

/**
 * A button that follows the finger. A mouse button stays pressed until the finger lifts, so you can hold it and
 * drag on the trackpad with another finger. With [repeat], [onChange] gets `true` again and again while held.
 */
@Composable
private fun HeldBarItem(button: BarButton, modifier: Modifier, repeat: Boolean, onChange: (Boolean) -> Unit) {
    var pressed by remember { mutableStateOf(false) }
    val current by rememberUpdatedState(onChange)
    BarCell(
        button = button,
        icon = button.icon,
        highlighted = pressed,
        modifier = modifier
            .background(if (pressed) MaterialTheme.colorScheme.primaryContainer else Color.Transparent)
            .semantics(mergeDescendants = true) {
                role = Role.Button
                onClick {
                    current(true)
                    current(false)
                    true
                }
            }
            .pointerInput(Unit) {
                awaitEachGesture {
                    awaitFirstDown(requireUnconsumed = false).consume()
                    pressed = true
                    current(true)
                    try {
                        if (repeat) {
                            var wait = 420L
                            while (withTimeoutOrNull(wait) { waitForRelease() } == null) {
                                current(true)
                                wait = 90L
                            }
                        } else {
                            waitForRelease()
                        }
                    } finally {
                        pressed = false
                        current(false)
                    }
                }
            },
    )
}
