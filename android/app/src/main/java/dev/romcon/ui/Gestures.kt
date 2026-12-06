package dev.romcon.ui

import dev.romcon.data.SideSwipe
import dev.romcon.input.Feel
import dev.romcon.input.Vk
import dev.romcon.net.Proto
import kotlin.math.abs
import kotlin.math.hypot
import kotlin.math.ln

/** Two fingers have to move this far, in dp, apart or together or side by side, before the pad decides between scrolling and zooming. */
internal const val PINCH_DECIDE_DP = 10f

/** Fingers spreading this much further apart zoom in one step, as one notch of the mouse wheel with Ctrl held. */
private const val ZOOM_STEP = 1.25f

/** Wheel units in one notch of a mouse wheel. */
private const val NOTCH = 120

/** Three or four fingers have to travel this far, in dp, before a swipe does anything. */
internal const val SWIPE_DP = 40f

/** While switching apps, each further step of the fingers, in dp, moves one more app along. */
internal const val APP_STEP_DP = 56f

/**
 * Whether two fingers that have moved [panDp] together and spread [spreadDp] apart (negative when pinching in) are
 * zooming (true) or scrolling (false), or null while it's too soon to tell. Fingers mostly moving apart or together
 * zoom; fingers mostly moving side by side scroll.
 */
internal fun pinchOrScroll(panDp: Float, spreadDp: Float): Boolean? = when {
    abs(spreadDp) > PINCH_DECIDE_DP && abs(spreadDp) > panDp -> true
    panDp > PINCH_DECIDE_DP -> false
    else -> null
}

/**
 * Pinch to zoom, as a precision touchpad does it for apps that don't take touch gestures: Ctrl is held down for
 * the whole pinch and the wheel turns a notch each time the fingers spread or close by [ZOOM_STEP]. Whole notches
 * only, because browsers zoom a full step for any Ctrl+wheel turn, however small.
 */
internal class PinchZoom(private val actions: PointerActions) {
    private var notches = 0f
    private var holding = false

    fun start() {
        if (holding) return
        actions.hold(Vk.CTRL, true)
        holding = true
    }

    /** The spread between the fingers grew by a factor of [ratio] (below 1 when pinching in). */
    fun zoom(ratio: Float) {
        if (!holding || ratio <= 0f) return
        notches += ln(ratio) / ln(ZOOM_STEP)
        val whole = notches.toInt()
        if (whole == 0) return
        notches -= whole
        // Spreading zooms in, which is the wheel turning up (positive).
        actions.scroll(whole * NOTCH, 0)
        actions.haptic(Feel.NOTCH)
    }

    fun end() {
        if (!holding) return
        holding = false
        actions.hold(Vk.CTRL, false)
    }
}

/**
 * A three- or four-finger swipe, like a precision touchpad's: up for Task View, down to show the desktop, and
 * sideways to switch apps or desktops. With [sideways] at [SideSwipe.APPS], Alt stays held until the fingers lift,
 * so the switcher stays open while the fingers keep moving through it. Desktops switch once per swipe.
 * Movement is in dp, positive to the right and down.
 */
internal class Swipe(private val actions: PointerActions, private val sideways: SideSwipe) {
    private var x = 0f
    private var y = 0f
    private var done = false
    private var holdingAlt = false

    /** The way the switch started, 1 right or -1 left: going further that way moves further back through the apps. */
    private var appDirection = 0
    private var appOrigin = 0f
    private var appSteps = 0

    /** Nothing has happened yet, so the swipe can still start over, say with another finger landing. */
    val idle: Boolean get() = !done

    fun move(dxDp: Float, dyDp: Float) {
        x += dxDp
        y += dyDp
        if (holdingAlt) {
            // Coming back past where it started picks the app that was showing; no further than that.
            val target = ((x - appOrigin) * appDirection / APP_STEP_DP).toInt().coerceAtLeast(-1)
            while (appSteps < target) {
                actions.shortcut(Vk.TAB, 0)
                appSteps++
                actions.haptic(Feel.NOTCH)
            }
            while (appSteps > target) {
                actions.shortcut(Vk.TAB, Proto.MOD_SHIFT)
                appSteps--
                actions.haptic(Feel.NOTCH)
            }
            return
        }
        if (done || hypot(x, y) < SWIPE_DP) return
        done = true
        if (abs(y) >= abs(x)) {
            if (y < 0) actions.shortcut(Vk.TAB, Proto.MOD_WIN) else actions.shortcut(Vk.letter('D'), Proto.MOD_WIN)
            actions.haptic(Feel.CLICK)
            return
        }
        val right = x > 0
        when (sideways) {
            SideSwipe.APPS -> {
                // Alt+Tab, held: the first step always goes to the app used before this one, whichever way the swipe went.
                actions.hold(Vk.ALT, true)
                holdingAlt = true
                actions.shortcut(Vk.TAB, 0)
                actions.haptic(Feel.NOTCH)
                appDirection = if (right) 1 else -1
                appOrigin = x
                appSteps = 0
            }
            // Like on a touchpad, the desktops follow the fingers: swiping left brings in the one to the right.
            SideSwipe.DESKTOPS -> if (actions.desktop(if (right) -1 else 1)) actions.haptic(Feel.CLICK)
        }
    }

    /** The fingers lifted: letting go of Alt switches to the app picked. */
    fun end() {
        if (!holdingAlt) return
        holdingAlt = false
        actions.hold(Vk.ALT, false)
    }
}
