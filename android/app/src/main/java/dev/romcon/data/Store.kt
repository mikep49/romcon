package dev.romcon.data

import android.content.Context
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

/** What three fingers swiping sideways switch between; four fingers switch the other. Saved by name. */
enum class SideSwipe {
    APPS,
    DESKTOPS,
    ;

    val other: SideSwipe get() = if (this == APPS) DESKTOPS else APPS
}

/**
 * A button that can sit on the bar under the trackpad. The names are saved in preferences, so don't rename them.
 * [label] is the short text under the icon; [title] names it in Settings, and [summary] says what's in it when the name doesn't.
 */
enum class BarButton(val label: String, val title: String, val summary: String? = null) {
    KEYBOARD("Keyboard", "Keyboard"),
    WINDOWS("Windows", "Windows key"),
    SHORTCUTS("Shortcuts", "Shortcuts", "Copy, paste, undo and more"),
    FOLDER("Folder", "Folder", "Opens a tray with more buttons"),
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
    /** Buttons in the tray that Folder opens from [bottomBar]. None of them is also on [bottomBar]. */
    val folder: List<BarItem> = emptyList(),
    /** Buttons the user made; each may be on [bottomBar], in [folder], or in neither. */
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
    /** Two fingers spreading apart or pinching together zoom, as Ctrl and the mouse wheel. */
    val pinchZoom: Boolean = true,
    /** Three- and four-finger swipes: up for Task View, down for the desktop, sideways to switch apps or desktops. */
    val swipeGestures: Boolean = true,
    /** What three fingers swiping sideways switch; four fingers switch the other. */
    val threeFingerSideways: SideSwipe = SideSwipe.APPS,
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
    /** How pointer movement and scrolling travel. UDP falls back to TCP by itself while UDP can't get through. */
    val transport: Transport = Transport.UDP,
    /** Show media controls on the lock screen while a paired PC plays something. */
    val lockScreenMedia: Boolean = true,
    /** While the PC plays, the phone's volume buttons change the PC's volume. */
    val volumeKeys: Boolean = true,
    /** How long the media link stays connected after the app is closed, in minutes, or [BackgroundLimit.NONE]. */
    val backgroundMinutes: Int = BackgroundLimit.NONE,
) {
    fun shortcut(id: String): CustomShortcut? = shortcuts.firstOrNull { it.id == id }

    /** Folder is on the bar, so the buttons in [folder] can be reached. */
    val hasFolder: Boolean get() = BarItem.FOLDER in bottomBar

    /** It can be tapped under the trackpad: it's on the bar, or in the folder while Folder is on the bar. */
    fun reachable(item: BarItem): Boolean = item in bottomBar || (hasFolder && item in folder)

    /** The name Settings shows for a button on the bar. */
    fun titleOf(item: BarItem): String = when (item) {
        is BarItem.Builtin -> item.button.title
        is BarItem.Custom -> shortcut(item.id)?.title.orEmpty()
    }
}

/**
 * Everything lives in app-private storage, and backups are disabled in the manifest so tokens never leave the phone.
 * Pairing tokens are also encrypted with a key held by the Android Keystore.
 */
class Store(context: Context) {
    private companion object {
        /** The app and the media link service each have a Store; saving the PC list goes one at a time. */
        val pcsLock = Any()
    }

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

    /**
     * Pairing tokens are saved encrypted under "tokenEnc" (see [TokenCipher]). A token that can't be decrypted
     * loads as empty, so the PC turns the phone down and the app offers to pair again. Tokens found in plain
     * text under "token", from before encryption, are encrypted here and saved back.
     */
    fun loadPcs(): List<SavedPc> {
        val raw = prefs.getString("pcs", null) ?: return emptyList()
        var plain = false
        val pcs = try {
            val array = JSONArray(raw)
            (0 until array.length()).map { i ->
                val o = array.getJSONObject(i)
                val id = o.getString("id")
                val token = if (o.has("tokenEnc")) {
                    TokenCipher.decrypt(o.getString("tokenEnc"), id).orEmpty()
                } else {
                    o.optString("token").also { if (it.isNotEmpty()) plain = true }
                }
                SavedPc(
                    id = id,
                    name = o.getString("name"),
                    host = o.getString("host"),
                    port = o.getInt("port"),
                    fingerprint = o.getString("fingerprint"),
                    token = token,
                    lastUsed = o.optLong("lastUsed"),
                )
            }
        } catch (_: Exception) {
            return emptyList()
        }
        if (plain) savePcs(pcs, onlyIfStill = raw)
        return pcs
    }

    fun savePcs(pcs: List<SavedPc>) = savePcs(pcs, onlyIfStill = null)

    /** With [onlyIfStill], writes only while the saved list is still that one, so a stale list never wins. */
    private fun savePcs(pcs: List<SavedPc>, onlyIfStill: String?): Unit = synchronized(pcsLock) {
        val raw = prefs.getString("pcs", null)
        if (onlyIfStill != null && raw != onlyIfStill) return
        val stored = storedTokens(raw)
        val array = JSONArray()
        pcs.forEach { pc ->
            val o = JSONObject()
                .put("id", pc.id)
                .put("name", pc.name)
                .put("host", pc.host)
                .put("port", pc.port)
                .put("fingerprint", pc.fingerprint)
                .put("lastUsed", pc.lastUsed)
            if (pc.token.isEmpty()) {
                // It couldn't be decrypted, maybe only for a moment: keep what was saved rather than lose the pairing.
                stored[pc.id]?.let { o.put("tokenEnc", it) }
            } else {
                // Without a working Keystore, keep it as before rather than break pairing; a later load tries again.
                TokenCipher.encrypt(pc.token, pc.id)?.let { o.put("tokenEnc", it) } ?: o.put("token", pc.token)
            }
            array.put(o)
        }
        val json = array.toString()
        if (json != raw) prefs.edit { putString("pcs", json) }
    }

    /** The encrypted tokens in a saved list, by PC id. */
    private fun storedTokens(raw: String?): Map<String, String> = try {
        val array = JSONArray(raw ?: return emptyMap())
        (0 until array.length()).map { array.getJSONObject(it) }
            .filter { it.has("tokenEnc") }
            .associate { it.getString("id") to it.getString("tokenEnc") }
    } catch (_: Exception) {
        emptyMap()
    }

    fun loadSettings(): AppSettings {
        val d = AppSettings()
        val shortcuts = loadShortcuts()
        val ids = shortcuts.map { it.id }.toSet()
        val bar = BarItem.parse(prefs.getString("bottomBar", null), ids)
        return AppSettings(
            theme = prefs.getString("theme", null)?.let { name -> ThemeMode.entries.firstOrNull { it.name == name } } ?: d.theme,
            bottomBar = bar,
            folder = BarItem.parseFolder(prefs.getString("barFolder", null), ids, bar),
            shortcuts = shortcuts,
            pointerSpeed = prefs.getFloat("pointerSpeed", d.pointerSpeed),
            acceleration = prefs.getFloat("acceleration", d.acceleration),
            scrollSpeed = prefs.getFloat("scrollSpeed", d.scrollSpeed),
            naturalScroll = prefs.getBoolean("naturalScroll", d.naturalScroll),
            smoothScroll = prefs.getBoolean("smoothScroll", d.smoothScroll),
            scrollMomentum = prefs.getBoolean("scrollMomentum", d.scrollMomentum),
            scrollBar = prefs.getBoolean("scrollBar", d.scrollBar),
            scrollBarReversed = prefs.getBoolean("scrollBarReversed", d.scrollBarReversed),
            tapToClick = prefs.getBoolean("tapToClick", d.tapToClick),
            backButton = prefs.getBoolean("backButton", d.backButton),
            forwardButton = prefs.getBoolean("forwardButton", d.forwardButton),
            desktopButtons = prefs.getBoolean("desktopButtons", d.desktopButtons),
            pinchZoom = prefs.getBoolean("pinchZoom", d.pinchZoom),
            swipeGestures = prefs.getBoolean("swipeGestures", d.swipeGestures),
            threeFingerSideways = prefs.getString("threeFingerSideways", null)
                ?.let { name -> SideSwipe.entries.firstOrNull { it.name == name } } ?: d.threeFingerSideways,
            typingPreview = prefs.getBoolean("typingPreview", d.typingPreview),
            hideKeyboardOnEnter = prefs.getBoolean("hideKeyboardOnEnter", d.hideKeyboardOnEnter),
            haptics = prefs.getBoolean("haptics", d.haptics),
            hapticIntensity = prefs.getInt("hapticIntensity", d.hapticIntensity).coerceIn(Haptics.MIN_INTENSITY, Haptics.MAX_INTENSITY),
            scrollNotches = prefs.getBoolean("scrollNotches", d.scrollNotches),
            keepScreenOn = prefs.getBoolean("keepScreenOn", d.keepScreenOn),
            lockButton = prefs.getBoolean("lockButton", d.lockButton),
            transport = loadTransport(d.transport),
            lockScreenMedia = prefs.getBoolean("lockScreenMedia", d.lockScreenMedia),
            volumeKeys = prefs.getBoolean("volumeKeys", d.volumeKeys),
            backgroundMinutes = prefs.getInt("backgroundMinutes", d.backgroundMinutes).takeIf { it in BackgroundLimit.CHOICES } ?: d.backgroundMinutes,
        )
    }

    /**
     * Read from "pointerTransport". Before UDP was the default, every save wrote TCP under "transport" whether
     * or not it was ever chosen, so only a UDP found there is carried over and anything else gets the default.
     */
    private fun loadTransport(default: Transport): Transport {
        fun parse(key: String) = prefs.getString(key, null)?.let { name -> Transport.entries.firstOrNull { it.name == name } }
        return parse("pointerTransport") ?: Transport.UDP.takeIf { parse("transport") == it } ?: default
    }

    fun saveSettings(s: AppSettings) {
        prefs.edit {
            putString("theme", s.theme.name)
            putString("bottomBar", BarItem.format(s.bottomBar))
            putString("barFolder", BarItem.format(s.folder))
            putString("shortcuts", shortcutsJson(s.shortcuts))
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
            putBoolean("pinchZoom", s.pinchZoom)
            putBoolean("swipeGestures", s.swipeGestures)
            putString("threeFingerSideways", s.threeFingerSideways.name)
            putBoolean("typingPreview", s.typingPreview)
            putBoolean("hideKeyboardOnEnter", s.hideKeyboardOnEnter)
            putBoolean("haptics", s.haptics)
            putInt("hapticIntensity", s.hapticIntensity)
            putBoolean("scrollNotches", s.scrollNotches)
            putBoolean("keepScreenOn", s.keepScreenOn)
            putBoolean("lockButton", s.lockButton)
            putString("pointerTransport", s.transport.name)
            putBoolean("lockScreenMedia", s.lockScreenMedia)
            putBoolean("volumeKeys", s.volumeKeys)
            putInt("backgroundMinutes", s.backgroundMinutes)
        }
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
