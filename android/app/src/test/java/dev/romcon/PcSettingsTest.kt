package dev.romcon

import dev.romcon.data.AppSettings
import dev.romcon.data.BarButton
import dev.romcon.data.BarItem
import dev.romcon.data.CustomShortcut
import dev.romcon.data.KeyCombo
import dev.romcon.data.ThemeMode
import dev.romcon.data.Transport
import org.junit.Assert.assertEquals
import org.junit.Test

class PcSettingsTest {
    private val shortcut = CustomShortcut("abc123", "Launcher", listOf(KeyCombo(0x20, 2)))

    private val shared = AppSettings(
        theme = ThemeMode.DARK,
        shortcuts = listOf(shortcut),
        haptics = false,
        lockScreenMedia = false,
        perPc = true,
    )

    private val ownPc = AppSettings(
        bottomBar = listOf(BarItem.Custom("abc123"), BarItem.Builtin(BarButton.ESC)),
        pointerSpeed = 2.5f,
        acceleration = 0.2f,
        scrollSpeed = 0.5f,
        naturalScroll = false,
        smoothScroll = false,
        scrollMomentum = false,
        scrollBar = false,
        scrollBarReversed = true,
        tapToClick = false,
        backButton = true,
        forwardButton = true,
        desktopButtons = true,
        typingPreview = false,
        hideKeyboardOnEnter = false,
        keepScreenOn = false,
        lockButton = true,
        transport = Transport.UDP,
        // These belong to the phone, so a PC's copy of them is ignored.
        theme = ThemeMode.LIGHT,
        haptics = true,
        lockScreenMedia = true,
    )

    @Test
    fun pcKeepsItsOwnBarMouseKeyboardAndConnection() {
        assertEquals(
            shared.copy(
                bottomBar = ownPc.bottomBar,
                pointerSpeed = 2.5f,
                acceleration = 0.2f,
                scrollSpeed = 0.5f,
                naturalScroll = false,
                smoothScroll = false,
                scrollMomentum = false,
                scrollBar = false,
                scrollBarReversed = true,
                tapToClick = false,
                backButton = true,
                forwardButton = true,
                desktopButtons = true,
                typingPreview = false,
                hideKeyboardOnEnter = false,
                keepScreenOn = false,
                lockButton = true,
                transport = Transport.UDP,
            ),
            shared.withPcPart(ownPc),
        )
    }

    @Test
    fun themeHapticsMediaAndShortcutsStayTheSameForEveryPc() {
        val combined = shared.withPcPart(ownPc)
        assertEquals(ThemeMode.DARK, combined.theme)
        assertEquals(false, combined.haptics)
        assertEquals(false, combined.lockScreenMedia)
        assertEquals(listOf(shortcut), combined.shortcuts)
        assertEquals(true, combined.perPc)
    }

    @Test
    fun takingBackTheSharedPartRestoresTheSharedSettings() {
        // What updateSettings does with a change made on one PC's page: the shared settings take only the phone's part.
        val changedOnPc = shared.withPcPart(ownPc).copy(hapticIntensity = 30)
        assertEquals(shared.copy(hapticIntensity = 30), changedOnPc.withPcPart(shared))
    }
}
