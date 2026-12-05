package dev.romcon.data

import android.content.Context
import android.content.SharedPreferences
import android.os.Build
import android.provider.Settings
import androidx.core.content.edit
import dev.romcon.input.Haptics
import dev.romcon.media.BackgroundLimit
import org.json.JSONArray
import org.json.JSONObject
import java.util.UUID

/** A PC this phone has paired with. [token] is the secret the PC issued; [fingerprint] pins its certificate. */
data class SavedPc(
    val id: String,
    val name: String,
    val host: String,
    val port: Int,
    val fingerprint: String,
    val token: String,
    val lastUsed: Long,
)

/** App colours: follow the phone, or force light, dark, or pure-black dark for OLED screens. */
enum class ThemeMode { SYSTEM, LIGHT, DARK, OLED }

/**
 * How pointer movement and scrolling reach the PC: on the TCP connection with everything else, or as UDP
 * datagrams beside it. Clicks, keys and text always use TCP, where nothing is lost.
 */
enum class Transport { TCP, UDP }

/**
 * A button that can sit on the bar under the trackpad. The names are saved in preferences, so don't rename them.
 * [label] is the short text under the icon; [title] names it in Settings, and [summary] says what's in it when the name doesn't.
 */
enum class BarButton(val label: String, val title: String, val summary: String? = null) {
    KEYBOARD("Keyboard", "Keyboard"),
    WINDOWS("Windows", "Windows key"),
    SHORTCUTS("Shortcuts", "Shortcuts", "Copy, paste, undo and more"),
    KEYS("Keys", "Keys", "Esc, Tab, arrows, F1–F12"),
    MEDIA("Media", "Media", "Play, skip tracks and volume"),
    SEND_TEXT("Send text", "Send text", "Write on the phone, send it in one go"),
    SWITCH_APP("Switch app", "Switch app", "Alt+Tab"),
    TASK_VIEW("Task view", "Task view", "Win+Tab"),
    DESKTOP("Desktop", "Show desktop", "Win+D"),
    ESC("Esc", "Esc"),
    ENTER("Enter", "Enter"),
    COPY("Copy", "Copy"),
    PASTE("Paste", "Paste"),
    PLAY_PAUSE("Play", "Play / pause"),
    VOLUME_DOWN("Vol −", "Volume down"),
    VOLUME_UP("Vol +", "Volume up"),
    MUTE("Mute", "Mute"),
    LEFT_CLICK("Left", "Left click", "Hold it to drag"),
    RIGHT_CLICK("Right", "Right click"),
    MIDDLE_CLICK("Middle", "Middle click"),
}

data class AppSettings(
    val theme: ThemeMode = ThemeMode.SYSTEM,
    val bottomBar: List<BarItem> = BarItem.DEFAULT,
    /** Buttons the user made; each may or may not be on [bottomBar]. */
    val shortcuts: List<CustomShortcut> = emptyList(),
    val pointerSpeed: Float = 1.0f,
    val acceleration: Float = 0.6f,
    val scrollSpeed: Float = 1.0f,
    val naturalScroll: Boolean = true,
    val smoothScroll: Boolean = true,
    val scrollMomentum: Boolean = true,
    val scrollBar: Boolean = true,
    val scrollBarReversed: Boolean = false,
    val tapToClick: Boolean = true,
    /** A Back button along the bottom of the trackpad, like a mouse's side button. */
    val backButton: Boolean = false,
    /** A Forward button along the bottom of the trackpad, beside Back when both are on. */
    val forwardButton: Boolean = false,
    /** Numbered buttons along the top of the trackpad, one per virtual desktop on the PC, when it has more than one. */
    val desktopButtons: Boolean = false,
    val typingPreview: Boolean = true,
    /** The phone keyboard closes after its Enter key, as after sending a message or a search. */
    val hideKeyboardOnEnter: Boolean = true,
    /** The phone vibrates on clicks, drags and key presses, like a laptop's haptic touchpad. */
    val haptics: Boolean = true,
    /** How strongly, in percent of what the phone's motor can do. */
    val hapticIntensity: Int = Haptics.DEFAULT_INTENSITY,
    /** A light tick for each mouse-wheel notch while sliding along the scroll bar. */
    val scrollNotches: Boolean = true,
    val keepScreenOn: Boolean = true,
    /** A lock button on the control screen. Off by default: a locked PC can only be unlocked at the PC. */
    val lockButton: Boolean = false,
    val transport: Transport = Transport.TCP,
    /** Show media controls on the lock screen while a paired PC plays something. */
    val lockScreenMedia: Boolean = true,
    /** While the PC plays, the phone's volume buttons change the PC's volume. */
    val volumeKeys: Boolean = true,
    /** How long the media link stays connected after the app is closed, in minutes, or [BackgroundLimit.NONE]. */
    val backgroundMinutes: Int = BackgroundLimit.NONE,
    /**
     * Each paired PC keeps its own bottom bar, mouse, keyboard, connection and general settings (see [withPcPart]),
     * instead of all PCs sharing these. The rest, and the shortcuts themselves, stay the same for every PC.
     */
    val perPc: Boolean = false,
) {
    /** These settings, with the ones a PC can have for itself taken from [pc]. */
    fun withPcPart(pc: AppSettings): AppSettings = copy(
        bottomBar = pc.bottomBar,
        pointerSpeed = pc.pointerSpeed,
        acceleration = pc.acceleration,
        scrollSpeed = pc.scrollSpeed,
        naturalScroll = pc.naturalScroll,
        smoothScroll = pc.smoothScroll,
        scrollMomentum = pc.scrollMomentum,
        scrollBar = pc.scrollBar,
        scrollBarReversed = pc.scrollBarReversed,
        tapToClick = pc.tapToClick,
        backButton = pc.backButton,
        forwardButton = pc.forwardButton,
        desktopButtons = pc.desktopButtons,
        typingPreview = pc.typingPreview,
        hideKeyboardOnEnter = pc.hideKeyboardOnEnter,
        keepScreenOn = pc.keepScreenOn,
        lockButton = pc.lockButton,
        transport = pc.transport,
    )

    fun shortcut(id: String): CustomShortcut? = shortcuts.firstOrNull { it.id == id }

    /** The name Settings shows for a button on the bar. */
    fun titleOf(item: BarItem): String = when (item) {
        is BarItem.Builtin -> item.button.title
        is BarItem.Custom -> shortcut(item.id)?.title.orEmpty()
    }
}

/** Everything lives in app-private storage, and backups are disabled in the manifest so tokens never leave the phone. */
class Store(private val context: Context) {
    private val prefs = context.getSharedPreferences("romcon", Context.MODE_PRIVATE)
    private val resolver = context.contentResolver

    val deviceId: String
        get() = prefs.getString("device_id", null) ?: UUID.randomUUID().toString().also { id ->
            prefs.edit { putString("device_id", id) }
        }

    val deviceName: String
        get() {
            val name = try {
                Settings.Global.getString(resolver, Settings.Global.DEVICE_NAME)
            } catch (_: Exception) {
                null
            }
            if (!name.isNullOrBlank()) return name
            val maker = Build.MANUFACTURER.replaceFirstChar { it.uppercase() }
            return if (Build.MODEL.startsWith(maker, ignoreCase = true)) Build.MODEL else "$maker ${Build.MODEL}"
        }

    fun loadPcs(): List<SavedPc> {
        val raw = prefs.getString("pcs", null) ?: return emptyList()
        return try {
            val array = JSONArray(raw)
            (0 until array.length()).map { i ->
                val o = array.getJSONObject(i)
                SavedPc(
                    id = o.getString("id"),
                    name = o.getString("name"),
                    host = o.getString("host"),
                    port = o.getInt("port"),
                    fingerprint = o.getString("fingerprint"),
                    token = o.getString("token"),
                    lastUsed = o.optLong("lastUsed"),
                )
            }
        } catch (_: Exception) {
            emptyList()
        }
    }

    fun savePcs(pcs: List<SavedPc>) {
        val array = JSONArray()
        pcs.forEach { pc ->
            array.put(
                JSONObject()
                    .put("id", pc.id)
                    .put("name", pc.name)
                    .put("host", pc.host)
                    .put("port", pc.port)
                    .put("fingerprint", pc.fingerprint)
                    .put("token", pc.token)
                    .put("lastUsed", pc.lastUsed),
            )
        }
        prefs.edit { putString("pcs", array.toString()) }
    }

    /** The settings every PC shares, or, with [AppSettings.perPc], the ones a PC starts with until it has its own. */
    fun loadSettings(): AppSettings {
        val d = AppSettings()
        val shortcuts = loadShortcuts()
        return readPcPart(prefs, d, shortcuts.map { it.id }.toSet()).copy(
            theme = prefs.getString("theme", null)?.let { name -> ThemeMode.entries.firstOrNull { it.name == name } } ?: d.theme,
            shortcuts = shortcuts,
            haptics = prefs.getBoolean("haptics", d.haptics),
            hapticIntensity = prefs.getInt("hapticIntensity", d.hapticIntensity).coerceIn(Haptics.MIN_INTENSITY, Haptics.MAX_INTENSITY),
            scrollNotches = prefs.getBoolean("scrollNotches", d.scrollNotches),
            lockScreenMedia = prefs.getBoolean("lockScreenMedia", d.lockScreenMedia),
            volumeKeys = prefs.getBoolean("volumeKeys", d.volumeKeys),
            backgroundMinutes = prefs.getInt("backgroundMinutes", d.backgroundMinutes).takeIf { it in BackgroundLimit.CHOICES } ?: d.backgroundMinutes,
            perPc = prefs.getBoolean("perPc", d.perPc),
        )
    }

    fun saveSettings(s: AppSettings) {
        prefs.edit {
            writePcPart(s)
            putString("theme", s.theme.name)
            putString("shortcuts", shortcutsJson(s.shortcuts))
            putBoolean("haptics", s.haptics)
            putInt("hapticIntensity", s.hapticIntensity)
            putBoolean("scrollNotches", s.scrollNotches)
            putBoolean("lockScreenMedia", s.lockScreenMedia)
            putBoolean("volumeKeys", s.volumeKeys)
            putInt("backgroundMinutes", s.backgroundMinutes)
            putBoolean("perPc", s.perPc)
        }
    }

    /**
     * The settings the PC [pcId] has for itself, on top of [shared], or null if it has none yet.
     * Each PC's are kept in a preferences file of their own, under the same names as the shared ones.
     */
    fun loadPcSettings(pcId: String, shared: AppSettings): AppSettings? {
        val p = pcPrefs(pcId)
        if (!p.contains("bottomBar")) return null
        return shared.withPcPart(readPcPart(p, shared, shared.shortcuts.map { it.id }.toSet()))
    }

    /** Saves the part of [s] that [pcId] keeps for itself. */
    fun savePcSettings(pcId: String, s: AppSettings) {
        pcPrefs(pcId).edit { writePcPart(s) }
    }

    fun deletePcSettings(pcId: String) {
        // Cleared at once (an apply() would write the file back after it's deleted), so nothing stale stays in memory either.
        pcPrefs(pcId).edit(commit = true) { clear() }
        context.deleteSharedPreferences(pcPrefsName(pcId))
    }

    private fun pcPrefsName(pcId: String) = "romcon_pc_" + pcId.filter { it.isLetterOrDigit() || it == '-' }

    private fun pcPrefs(pcId: String) = context.getSharedPreferences(pcPrefsName(pcId), Context.MODE_PRIVATE)

    /** Reads what [AppSettings.withPcPart] covers from [p], falling back to [d]; everything else comes from [d]. */
    private fun readPcPart(p: SharedPreferences, d: AppSettings, shortcutIds: Set<String>) = d.copy(
        bottomBar = p.getString("bottomBar", null)?.let { BarItem.parse(it, shortcutIds) } ?: d.bottomBar,
        pointerSpeed = p.getFloat("pointerSpeed", d.pointerSpeed),
        acceleration = p.getFloat("acceleration", d.acceleration),
        scrollSpeed = p.getFloat("scrollSpeed", d.scrollSpeed),
        naturalScroll = p.getBoolean("naturalScroll", d.naturalScroll),
        smoothScroll = p.getBoolean("smoothScroll", d.smoothScroll),
        scrollMomentum = p.getBoolean("scrollMomentum", d.scrollMomentum),
        scrollBar = p.getBoolean("scrollBar", d.scrollBar),
        scrollBarReversed = p.getBoolean("scrollBarReversed", d.scrollBarReversed),
        tapToClick = p.getBoolean("tapToClick", d.tapToClick),
        backButton = p.getBoolean("backButton", d.backButton),
        forwardButton = p.getBoolean("forwardButton", d.forwardButton),
        desktopButtons = p.getBoolean("desktopButtons", d.desktopButtons),
        typingPreview = p.getBoolean("typingPreview", d.typingPreview),
        hideKeyboardOnEnter = p.getBoolean("hideKeyboardOnEnter", d.hideKeyboardOnEnter),
        keepScreenOn = p.getBoolean("keepScreenOn", d.keepScreenOn),
        lockButton = p.getBoolean("lockButton", d.lockButton),
        transport = p.getString("transport", null)?.let { name -> Transport.entries.firstOrNull { it.name == name } } ?: d.transport,
    )

    private fun SharedPreferences.Editor.writePcPart(s: AppSettings) {
        putString("bottomBar", BarItem.format(s.bottomBar))
        putFloat("pointerSpeed", s.pointerSpeed)
        putFloat("acceleration", s.acceleration)
        putFloat("scrollSpeed", s.scrollSpeed)
        putBoolean("naturalScroll", s.naturalScroll)
        putBoolean("smoothScroll", s.smoothScroll)
        putBoolean("scrollMomentum", s.scrollMomentum)
        putBoolean("scrollBar", s.scrollBar)
        putBoolean("scrollBarReversed", s.scrollBarReversed)
        putBoolean("tapToClick", s.tapToClick)
        putBoolean("backButton", s.backButton)
        putBoolean("forwardButton", s.forwardButton)
        putBoolean("desktopButtons", s.desktopButtons)
        putBoolean("typingPreview", s.typingPreview)
        putBoolean("hideKeyboardOnEnter", s.hideKeyboardOnEnter)
        putBoolean("keepScreenOn", s.keepScreenOn)
        putBoolean("lockButton", s.lockButton)
        putString("transport", s.transport.name)
    }

    private fun loadShortcuts(): List<CustomShortcut> {
        val raw = prefs.getString("shortcuts", null) ?: return emptyList()
        return try {
            val array = JSONArray(raw)
            (0 until array.length()).mapNotNull { i ->
                val o = array.getJSONObject(i)
                val keys = o.getJSONArray("keys").let { k ->
                    (0 until k.length()).map { j ->
                        val key = k.getJSONObject(j)
                        KeyCombo(key.getInt("vk"), key.optInt("mods") and 0xF, key.optInt("wait").takeIf { it in Wait.MIN_MS..Wait.MAX_MS } ?: 0)
                    }
                }.filter { it.vk in 1..0xFE }.take(CustomShortcut.MAX_KEYS).mapIndexed { j, k -> if (j == 0) k.copy(waitMs = 0) else k }
                CustomShortcut(
                    id = o.getString("id").takeIf { id -> id.isNotEmpty() && id.all { it.isLetterOrDigit() } } ?: return@mapNotNull null,
                    name = o.optString("name"),
                    keys = keys,
                    icon = o.optString("icon", CustomShortcut.DEFAULT_ICON),
                    image = o.optString("image").takeIf { ShortcutImages.isValidName(it) },
                ).takeIf { it.ready }
            }.distinctBy { it.id }
        } catch (_: Exception) {
            emptyList()
        }
    }

    private fun shortcutsJson(shortcuts: List<CustomShortcut>): String {
        val array = JSONArray()
        shortcuts.forEach { sc ->
            val keys = JSONArray()
            sc.keys.forEach { k -> keys.put(JSONObject().put("vk", k.vk).put("mods", k.mods).apply { if (k.waitMs > 0) put("wait", k.waitMs) }) }
            array.put(
                JSONObject()
                    .put("id", sc.id)
                    .put("name", sc.name)
                    .put("keys", keys)
                    .put("icon", sc.icon)
                    .apply { sc.image?.let { put("image", it) } },
            )
        }
        return array.toString()
    }

    /** When the app last left the screen, by the wall clock; 0 while it's open. */
    var closedAt: Long
        get() = prefs.getLong("closedAt", 0)
        set(value) = prefs.edit { putLong("closedAt", value) }

    /**
     * Fingerprints of paired PCs whose RomCon is too old to say what's playing. The background media link
     * leaves those alone, because an old PC would take it for a phone connecting to control it.
     */
    fun pcsWithoutMedia(): Set<String> = prefs.getStringSet("pcsWithoutMedia", null)?.toSet() ?: emptySet()

    /** Records what a PC said about itself when the phone signed in. Returns true if that is news. */
    fun setMediaSupport(fingerprint: String, supported: Boolean): Boolean {
        val without = pcsWithoutMedia()
        if (supported != (fingerprint in without)) return false
        prefs.edit { putStringSet("pcsWithoutMedia", if (supported) without - fingerprint else without + fingerprint) }
        return true
    }
}
