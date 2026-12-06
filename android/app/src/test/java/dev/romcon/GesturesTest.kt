package dev.romcon

import dev.romcon.data.SideSwipe
import dev.romcon.input.Feel
import dev.romcon.input.Vk
import dev.romcon.net.Proto
import dev.romcon.ui.APP_STEP_DP
import dev.romcon.ui.PinchZoom
import dev.romcon.ui.PointerActions
import dev.romcon.ui.SWIPE_DP
import dev.romcon.ui.Swipe
import dev.romcon.ui.pinchOrScroll
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class GesturesTest {
    /** Records what reaches the PC, one line per message, and how many desktops along [desktop] may go. */
    private class Recorder(val desktops: IntRange = -1..1) : PointerActions {
        val sent = mutableListOf<String>()
        val feels = mutableListOf<Feel>()

        override fun move(dx: Int, dy: Int) {
            sent += "move $dx $dy"
        }

        override fun scroll(vertical: Int, horizontal: Int) {
            sent += "scroll $vertical $horizontal"
        }

        override fun button(button: Int, down: Boolean) {
            sent += "button $button $down"
        }

        override fun click(button: Int) {
            sent += "click $button"
        }

        override fun hold(vk: Int, down: Boolean) {
            sent += "${if (down) "down" else "up"} ${name(vk)}"
        }

        override fun shortcut(vk: Int, mods: Int) {
            sent += "tap ${name(vk)} $mods"
        }

        override fun desktop(step: Int): Boolean {
            sent += "desktop $step"
            return step in desktops
        }

        override fun haptic(feel: Feel) {
            feels += feel
        }

        private fun name(vk: Int) = when (vk) {
            Vk.ALT -> "Alt"
            Vk.CTRL -> "Ctrl"
            Vk.TAB -> "Tab"
            Vk.letter('D') -> "D"
            else -> "0x%02X".format(vk)
        }
    }

    @Test
    fun twoFingersWaitUntilItsClearWhetherTheyScrollOrZoom() {
        assertNull(pinchOrScroll(panDp = 4f, spreadDp = 6f))
        assertEquals(true, pinchOrScroll(panDp = 3f, spreadDp = 14f))
        assertEquals(true, pinchOrScroll(panDp = 3f, spreadDp = -14f))
        assertEquals(false, pinchOrScroll(panDp = 14f, spreadDp = 2f))
        // Fingers drifting apart a little while scrolling still scroll.
        assertEquals(false, pinchOrScroll(panDp = 20f, spreadDp = 11f))
    }

    @Test
    fun pinchHoldsCtrlAndTurnsTheWheelInWholeNotches() {
        val r = Recorder()
        val zoom = PinchZoom(r)
        zoom.start()
        zoom.zoom(1.1f) // not yet a whole step
        zoom.zoom(1.2f) // 1.32 in all: one step in
        zoom.zoom(1.25f * 1.25f) // two more
        zoom.zoom(1f / (1.25f * 1.25f)) // back in by two steps, less what was left over: one step out
        zoom.end()
        assertEquals(listOf("down Ctrl", "scroll 120 0", "scroll 240 0", "scroll -120 0", "up Ctrl"), r.sent)
        assertEquals(3, r.feels.count { it == Feel.NOTCH })
    }

    @Test
    fun pinchNeverZoomsWithoutCtrlHeld() {
        val r = Recorder()
        val zoom = PinchZoom(r)
        zoom.zoom(4f)
        zoom.end()
        assertTrue(r.sent.isEmpty())
    }

    @Test
    fun swipeUpShowsTaskViewOnce() {
        val r = Recorder()
        val swipe = Swipe(r, SideSwipe.APPS)
        swipe.move(0f, -(SWIPE_DP - 1f))
        assertTrue(swipe.idle)
        swipe.move(0f, -2f)
        swipe.move(0f, -200f)
        swipe.end()
        assertFalse(swipe.idle)
        assertEquals(listOf("tap Tab ${Proto.MOD_WIN}"), r.sent)
    }

    @Test
    fun swipeDownShowsTheDesktop() {
        val r = Recorder()
        Swipe(r, SideSwipe.APPS).apply {
            move(5f, SWIPE_DP + 5f)
            end()
        }
        assertEquals(listOf("tap D ${Proto.MOD_WIN}"), r.sent)
    }

    @Test
    fun swipingSidewaysHoldsAltWhileMovingThroughTheApps() {
        val r = Recorder()
        val swipe = Swipe(r, SideSwipe.APPS)
        swipe.move(-(SWIPE_DP + 1f), 0f) // to the left: the app used before this one
        swipe.move(-APP_STEP_DP, 0f) // further left: one further back
        swipe.move(-APP_STEP_DP, 0f) // and another
        swipe.move(APP_STEP_DP, 0f) // back right: one nearer again
        swipe.end()
        assertEquals(
            listOf("down Alt", "tap Tab 0", "tap Tab 0", "tap Tab 0", "tap Tab ${Proto.MOD_SHIFT}", "up Alt"),
            r.sent,
        )
    }

    @Test
    fun comingBackPastTheStartPicksTheAppThatWasShowingAndNoFurther() {
        val r = Recorder()
        val swipe = Swipe(r, SideSwipe.APPS)
        swipe.move(SWIPE_DP + 1f, 0f)
        swipe.move(-5 * APP_STEP_DP, 0f)
        swipe.end()
        assertEquals(listOf("down Alt", "tap Tab 0", "tap Tab ${Proto.MOD_SHIFT}", "up Alt"), r.sent)
    }

    @Test
    fun desktopsFollowTheFingersOncePerSwipe() {
        val left = Recorder()
        Swipe(left, SideSwipe.DESKTOPS).apply {
            move(-(SWIPE_DP + 1f), 0f)
            move(-300f, 0f)
            end()
        }
        assertEquals(listOf("desktop 1"), left.sent)
        assertEquals(listOf(Feel.CLICK), left.feels)

        val right = Recorder()
        Swipe(right, SideSwipe.DESKTOPS).apply {
            move(SWIPE_DP + 1f, 0f)
            end()
        }
        assertEquals(listOf("desktop -1"), right.sent)
    }

    @Test
    fun noDesktopToGoToIsNotFelt() {
        val r = Recorder(desktops = IntRange.EMPTY)
        Swipe(r, SideSwipe.DESKTOPS).apply {
            move(SWIPE_DP + 1f, 0f)
            end()
        }
        assertTrue(r.feels.isEmpty())
    }
}
