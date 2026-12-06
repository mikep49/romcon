package dev.romcon.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.selection.selectableGroup
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material.icons.automirrored.filled.ArrowForward
import androidx.compose.material.icons.filled.KeyboardArrowDown
import androidx.compose.material.icons.filled.KeyboardArrowUp
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.material3.VerticalDivider
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.setValue
import androidx.compose.runtime.withFrameNanos
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.input.pointer.PointerInputChange
import androidx.compose.ui.input.pointer.PointerInputScope
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.input.pointer.util.VelocityTracker
import androidx.compose.ui.semantics.CustomAccessibilityAction
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.customActions
import androidx.compose.ui.semantics.onClick
import androidx.compose.ui.semantics.role
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.foundation.gestures.awaitEachGesture
import androidx.compose.foundation.gestures.awaitFirstDown
import dev.romcon.data.AppSettings
import dev.romcon.input.Feel
import dev.romcon.net.Desktops
import dev.romcon.net.Proto
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.launch
import kotlin.math.abs
import kotlin.math.exp
import kotlin.math.hypot
import kotlin.math.max
import kotlin.math.min

interface PointerActions {
    fun move(dx: Int, dy: Int)
    fun scroll(vertical: Int, horizontal: Int)
    fun button(button: Int, down: Boolean)
    fun click(button: Int)

    /** Holds the key with Windows virtual-key code [vk] down, or lets it go. */
    fun hold(vk: Int, down: Boolean)

    /** Taps [vk] with the modifiers [mods] (see [Proto.MOD_CTRL]) held for it. */
    fun shortcut(vk: Int, mods: Int)

    /** Shows the virtual desktop [step] places along from the one showing. False when there's none there. */
    fun desktop(step: Int): Boolean

    fun haptic(feel: Feel)
}

private const val TAP_MAX_MS = 250L
private const val DOUBLE_TAP_MS = 280L

/** PC pixels per dp of finger travel at pointer speed 1.0, before acceleration. */
private const val BASE_GAIN = 1.6f

/** Wheel units per dp of finger travel, two fingers on the pad or one on the scroll bar; Windows treats 120 units as one notch. */
private const val SCROLL_GAIN = 3f

/** Wheel units in one notch of a mouse wheel. */
private const val WHEEL_NOTCH = 120

/** Momentum scrolling never starts faster than this, in dp per second. */
private const val MAX_FLING = 4000f

/** With natural scrolling the content follows the fingers, like scrolling a page on the phone. */
private val AppSettings.padDirection: Float get() = if (naturalScroll) 1f else -1f

/** The scroll bar works like one on the PC: drag down to move down the page, unless reversed in Settings. */
private val AppSettings.barDirection: Float get() = if (scrollBarReversed) 1f else -1f

private enum class Axis { FREE, VERTICAL, HORIZONTAL }

/**
 * What the fingers on the pad are doing, settled once they move. More fingers landing can turn pointing into
 * scrolling or a swipe, and two fingers into a swipe until they've picked scrolling or zooming, but never back.
 */
private enum class PadMode { NONE, POINTER, TWO_FINGERS, SCROLL, ZOOM, SWIPE }

/** Turns finger travel (in dp) into whole PC pixels and wheel units, carrying fractions over between events. */
private class TrackpadMotion {
    var remX = 0f
    var remY = 0f
    var remV = 0f
    var remH = 0f
    var lastTapUp = 0L
    var lastTapPos = Offset.Zero
    var fling: Job? = null

    fun pointer(dxDp: Float, dyDp: Float, dtMs: Long, s: AppSettings, actions: PointerActions) {
        val speed = hypot(dxDp, dyDp) / dtMs.coerceAtLeast(1) // dp per ms
        val gain = BASE_GAIN * s.pointerSpeed * (1f + s.acceleration * min(speed, 3f))
        remX += dxDp * gain
        remY += dyDp * gain
        val ix = remX.toInt()
        val iy = remY.toInt()
        remX -= ix
        remY -= iy
        if (ix != 0 || iy != 0) actions.move(ix, iy)
    }

    /**
     * [direction] is 1 when the content should follow the finger and -1 when it should move the other way.
     * Returns the vertical wheel units sent.
     */
    fun scroll(dxDp: Float, dyDp: Float, direction: Float, s: AppSettings, actions: PointerActions): Int {
        val k = SCROLL_GAIN * s.scrollSpeed * direction
        remV += dyDp * k
        remH -= dxDp * k
        val step = if (s.smoothScroll) 1 else WHEEL_NOTCH
        val v = (remV / step).toInt() * step
        val h = (remH / step).toInt() * step
        remV -= v
        remH -= h
        if (v != 0 || h != 0) actions.scroll(v, h)
        return v
    }

    fun resetScroll() {
        remV = 0f
        remH = 0f
    }
}

/** With [AppSettings.desktopButtons] on and more than one of [desktops], buttons along the top call [onDesktop] with one's index. */
@Composable
fun Trackpad(
    settings: AppSettings,
    actions: PointerActions,
    modifier: Modifier = Modifier,
    desktops: Desktops = Desktops.SINGLE,
    onDesktop: (Int) -> Unit = {},
) {
    val motion = remember { TrackpadMotion() }
    val scope = rememberCoroutineScope()
    val currentSettings = rememberUpdatedState(settings)
    val currentActions = rememberUpdatedState(actions)
    val shape = RoundedCornerShape(28.dp)
    Row(modifier, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
        Column(
            modifier = Modifier
                .weight(1f)
                .fillMaxHeight()
                .clip(shape)
                .background(MaterialTheme.colorScheme.surfaceContainerHigh)
                .border(1.dp, MaterialTheme.colorScheme.outlineVariant.copy(alpha = 0.5f), shape),
        ) {
            if (settings.desktopButtons && desktops.count > 1) {
                DesktopButtons(desktops, { currentActions.value }, onDesktop)
            }
            Box(
                modifier = Modifier
                    .weight(1f)
                    .fillMaxWidth()
                    .pointerInput(Unit) {
                        trackpadGestures(motion, scope, { currentSettings.value }, { currentActions.value })
                    },
                contentAlignment = Alignment.Center,
            ) {
                // One short gesture per line, so nothing wraps on a narrow pad. Taps only work with tap to click on.
                Text(
                    if (settings.tapToClick) {
                        "Tap to click\nTwo-finger tap to right-click\nTwo fingers to scroll\nDouble-tap and slide to drag"
                    } else {
                        "Two fingers to scroll"
                    },
                    style = MaterialTheme.typography.bodySmall.copy(lineHeight = 22.sp),
                    color = MaterialTheme.colorScheme.onSurfaceVariant.copy(alpha = 0.55f),
                    textAlign = TextAlign.Center,
                    modifier = Modifier.padding(24.dp),
                )
            }
            if (settings.backButton || settings.forwardButton) {
                BackForwardButtons(back = settings.backButton, forward = settings.forwardButton) { currentActions.value }
            }
        }
        if (settings.scrollBar) {
            ScrollBar(motion, scope, { currentSettings.value }, { currentActions.value }, Modifier.width(44.dp).fillMaxHeight())
        }
    }
}

/**
 * A strip along the bottom of the trackpad with Back, Forward or both: the side buttons of a mouse, which go
 * back and forward in browsers and File Explorer. One alone fills the strip. Touches here never reach the
 * trackpad's gestures.
 */
@Composable
private fun BackForwardButtons(back: Boolean, forward: Boolean, actions: () -> PointerActions) {
    val line = MaterialTheme.colorScheme.outlineVariant.copy(alpha = 0.5f)
    HorizontalDivider(color = line)
    Row(Modifier.fillMaxWidth().height(52.dp)) {
        if (back) {
            SideButton("Back", Icons.AutoMirrored.Filled.ArrowBack, Proto.BUTTON_BACK, actions, Modifier.weight(1f))
        }
        if (back && forward) VerticalDivider(color = line)
        if (forward) {
            SideButton("Forward", Icons.AutoMirrored.Filled.ArrowForward, Proto.BUTTON_FORWARD, actions, Modifier.weight(1f))
        }
    }
}

/**
 * A strip along the top of the trackpad with a numbered button for each of the PC's virtual desktops, the one showing
 * picked out. They share the width; when more than fit, the strip scrolls sideways. Touches here never reach the trackpad.
 */
@Composable
private fun DesktopButtons(desktops: Desktops, actions: () -> PointerActions, onDesktop: (Int) -> Unit) {
    val line = MaterialTheme.colorScheme.outlineVariant.copy(alpha = 0.5f)
    BoxWithConstraints(Modifier.fillMaxWidth().height(48.dp)) {
        val dividers = (desktops.count - 1).dp
        val width = ((maxWidth - dividers) / desktops.count).coerceAtLeast(48.dp)
        Row(Modifier.fillMaxHeight().horizontalScroll(rememberScrollState()).selectableGroup()) {
            for (i in 0 until desktops.count) {
                if (i > 0) VerticalDivider(color = line)
                DesktopButton(i + 1, selected = i == desktops.current, Modifier.width(width)) {
                    actions().haptic(Feel.CLICK)
                    onDesktop(i)
                }
            }
        }
    }
    HorizontalDivider(color = line)
}

@Composable
private fun DesktopButton(number: Int, selected: Boolean, modifier: Modifier, onClick: () -> Unit) {
    val colors = MaterialTheme.colorScheme
    Box(
        modifier
            .fillMaxHeight()
            .selectable(selected = selected, role = Role.Tab, onClick = onClick)
            .semantics { contentDescription = "Desktop $number" },
        contentAlignment = Alignment.Center,
    ) {
        Box(
            Modifier
                .size(width = 40.dp, height = 30.dp)
                .background(if (selected) colors.secondaryContainer else Color.Transparent, CircleShape),
            contentAlignment = Alignment.Center,
        ) {
            Text(
                number.toString(),
                style = MaterialTheme.typography.labelLarge,
                color = if (selected) colors.onSecondaryContainer else colors.onSurfaceVariant.copy(alpha = 0.7f),
            )
        }
    }
}

/** Holds [button] down while the finger stays on it, felt going down and coming back up, like a laptop's touchpad buttons. */
@Composable
private fun SideButton(label: String, icon: ImageVector, button: Int, actions: () -> PointerActions, modifier: Modifier) {
    var pressed by remember { mutableStateOf(false) }
    val tint = MaterialTheme.colorScheme.onSurfaceVariant.copy(alpha = if (pressed) 0.9f else 0.7f)
    Row(
        modifier = modifier
            .fillMaxHeight()
            .background(if (pressed) MaterialTheme.colorScheme.surfaceContainerHighest else Color.Transparent)
            .clearAndSetSemantics {
                contentDescription = label
                role = Role.Button
                onClick {
                    val a = actions()
                    a.click(button)
                    a.haptic(Feel.FIRM)
                    true
                }
            }
            .pointerInput(Unit) {
                awaitEachGesture {
                    awaitFirstDown(requireUnconsumed = false).consume()
                    val a = actions()
                    pressed = true
                    a.button(button, true)
                    a.haptic(Feel.FIRM)
                    try {
                        waitForRelease()
                    } finally {
                        pressed = false
                        a.button(button, false)
                        a.haptic(Feel.RELEASE)
                    }
                }
            },
        horizontalArrangement = Arrangement.Center,
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Icon(icon, contentDescription = null, tint = tint, modifier = Modifier.size(20.dp))
        Spacer(Modifier.width(6.dp))
        Text(label, style = MaterialTheme.typography.labelLarge, color = tint)
    }
}

/** A strip as tall as the trackpad: slide one finger along it to scroll, as with the mouse wheel. */
@Composable
private fun ScrollBar(
    motion: TrackpadMotion,
    scope: CoroutineScope,
    settings: () -> AppSettings,
    actions: () -> PointerActions,
    modifier: Modifier,
) {
    var touched by remember { mutableStateOf(false) }
    val shape = RoundedCornerShape(22.dp)
    val hint = MaterialTheme.colorScheme.onSurfaceVariant.copy(alpha = if (touched) 0.9f else 0.55f)
    Column(
        modifier = modifier
            .clip(shape)
            .background(if (touched) MaterialTheme.colorScheme.surfaceContainerHighest else MaterialTheme.colorScheme.surfaceContainerHigh)
            .border(1.dp, MaterialTheme.colorScheme.outlineVariant.copy(alpha = 0.5f), shape)
            .semantics {
                contentDescription = "Scroll bar"
                // Three wheel notches at a time; positive is up.
                customActions = listOf(
                    CustomAccessibilityAction("Scroll up") { actions().scroll(360, 0); true },
                    CustomAccessibilityAction("Scroll down") { actions().scroll(-360, 0); true },
                )
            }
            .pointerInput(Unit) { scrollBarGestures(motion, scope, settings, actions) { touched = it } }
            .padding(vertical = 10.dp),
        horizontalAlignment = Alignment.CenterHorizontally,
    ) {
        Icon(Icons.Filled.KeyboardArrowUp, contentDescription = null, tint = hint)
        Box(
            Modifier
                .weight(1f)
                .padding(vertical = 6.dp)
                .width(4.dp)
                .background(MaterialTheme.colorScheme.onSurfaceVariant.copy(alpha = if (touched) 0.45f else 0.2f), CircleShape),
        )
        Icon(Icons.Filled.KeyboardArrowDown, contentDescription = null, tint = hint)
    }
}

private suspend fun PointerInputScope.scrollBarGestures(
    motion: TrackpadMotion,
    scope: CoroutineScope,
    settings: () -> AppSettings,
    actions: () -> PointerActions,
    onTouched: (Boolean) -> Unit,
) {
    val slop = viewConfiguration.touchSlop
    awaitEachGesture {
        val s = settings()
        val a = actions()
        val down = awaitFirstDown(requireUnconsumed = false)
        down.consume()
        motion.fling?.cancel()
        motion.resetScroll()
        onTouched(true)
        var travel = 0f
        var moving = false
        var total = 0f
        // Wheel units scrolled since the last notch, either way: the bar ticks like a mouse wheel as it turns.
        var sinceNotch = 0
        var lastTime = down.uptimeMillis
        var upTime = lastTime
        val velocity = VelocityTracker()

        try {
            while (true) {
                val event = awaitPointerEvent()
                event.changes.forEach { it.consume() }
                // Only the finger that started the gesture scrolls; a second one resting on the bar changes nothing.
                val finger = event.changes.firstOrNull { it.id == down.id } ?: break
                upTime = finger.uptimeMillis
                if (!finger.pressed) break
                val dy = finger.position.y - finger.previousPosition.y
                lastTime = upTime
                if (!moving) {
                    travel += abs(dy)
                    if (travel <= slop) continue
                    moving = true
                }
                val dyDp = dy / density
                total += dyDp
                velocity.addPosition(upTime, Offset(0f, total))
                sinceNotch += abs(motion.scroll(0f, dyDp, s.barDirection, s, a))
                if (sinceNotch >= WHEEL_NOTCH) {
                    sinceNotch %= WHEEL_NOTCH
                    if (s.scrollNotches) a.haptic(Feel.NOTCH)
                }
            }
        } finally {
            onTouched(false)
        }

        if (moving && s.scrollMomentum) {
            val vy = velocity.calculateVelocity().y
            if (abs(vy) > 300f && (upTime - lastTime) < 80) {
                motion.fling = scope.launch {
                    fling(motion, 0f, vy.coerceIn(-MAX_FLING, MAX_FLING), AppSettings::barDirection, settings, actions)
                }
            }
        }
    }
}

private suspend fun PointerInputScope.trackpadGestures(
    motion: TrackpadMotion,
    scope: CoroutineScope,
    settings: () -> AppSettings,
    actions: () -> PointerActions,
) {
    val slop = viewConfiguration.touchSlop
    val doubleTapRadius = 48.dp.toPx()
    // Below this, fingers are too close together for their spread to say anything about a pinch.
    val minSpread = 4.dp.toPx()
    awaitEachGesture {
        val s = settings()
        val a = actions()
        val down = awaitFirstDown(requireUnconsumed = false)
        motion.fling?.cancel()
        motion.resetScroll()
        val downTime = down.uptimeMillis
        // Tap, then touch again and move: drag with the left button held, like a laptop touchpad.
        val dragCandidate = s.tapToClick &&
            downTime - motion.lastTapUp < DOUBLE_TAP_MS &&
            (down.position - motion.lastTapPos).getDistance() < doubleTapRadius
        var maxPointers = 1
        var travel = 0f
        var moving = false
        var dragging = false
        var mode = PadMode.NONE
        var axis = Axis.FREE
        var scrollTotal = Offset.Zero
        // What two fingers do before it's clear whether they scroll or zoom; whichever it turns out to be gets all of it.
        var pendingPan = Offset.Zero
        var pendingSpread = 0f
        var pendingRatio = 1f
        val zoom = PinchZoom(a)
        var swipe: Swipe? = null
        var swipeFingers = 0
        var lastTime = downTime
        var upTime = downTime
        val velocity = VelocityTracker()

        fun scrollBy(dxDp: Float, dyDp: Float, t: Long) {
            scrollTotal += Offset(dxDp, dyDp)
            if (axis == Axis.FREE && scrollTotal.getDistance() > 12f) {
                axis = when {
                    abs(scrollTotal.y) > abs(scrollTotal.x) * 1.6f -> Axis.VERTICAL
                    abs(scrollTotal.x) > abs(scrollTotal.y) * 1.6f -> Axis.HORIZONTAL
                    else -> Axis.FREE
                }
            }
            velocity.addPosition(t, scrollTotal)
            motion.scroll(if (axis == Axis.VERTICAL) 0f else dxDp, if (axis == Axis.HORIZONTAL) 0f else dyDp, s.padDirection, s, a)
        }

        try {
            while (true) {
                val event = awaitPointerEvent()
                event.changes.forEach { it.consume() }
                upTime = event.changes.maxOf { it.uptimeMillis }
                val pressed = event.changes.count { it.pressed }
                if (pressed == 0) break
                maxPointers = max(maxPointers, pressed)

                val tracked = event.changes.filter { it.pressed && it.previousPressed }
                if (tracked.isEmpty()) continue
                var dx = 0f
                var dy = 0f
                for (c in tracked) {
                    dx += c.position.x - c.previousPosition.x
                    dy += c.position.y - c.previousPosition.y
                }
                dx /= tracked.size
                dy /= tracked.size
                val spreadBefore = spread(tracked, previous = true)
                val spreadAfter = spread(tracked, previous = false)
                val t = tracked[0].uptimeMillis
                val dt = t - lastTime
                lastTime = t

                if (!moving) {
                    // A pinch hardly moves the fingers' middle, so their spreading counts as moving too.
                    travel += hypot(dx, dy) + abs(spreadAfter - spreadBefore)
                    if (travel <= slop) continue
                    moving = true
                }
                val dxDp = dx / density
                val dyDp = dy / density

                if (!dragging) {
                    val undecided = mode == PadMode.NONE || mode == PadMode.POINTER || mode == PadMode.TWO_FINGERS
                    val moreFingers = mode == PadMode.SWIPE && pressed > swipeFingers && swipe?.idle == true
                    when {
                        pressed >= 3 && s.swipeGestures && (undecided || moreFingers) -> {
                            mode = PadMode.SWIPE
                            swipeFingers = min(pressed, 4)
                            swipe = Swipe(a, if (swipeFingers == 3) s.threeFingerSideways else s.threeFingerSideways.other)
                        }
                        pressed >= 2 && (mode == PadMode.NONE || mode == PadMode.POINTER) ->
                            mode = if (s.pinchZoom) PadMode.TWO_FINGERS else PadMode.SCROLL
                        mode == PadMode.NONE && maxPointers == 1 -> mode = PadMode.POINTER
                    }
                }

                when (mode) {
                    PadMode.POINTER -> {
                        if (dragCandidate && !dragging) {
                            // The button goes down as the drag starts, and is felt going down, like pressing a touchpad.
                            a.button(Proto.BUTTON_LEFT, true)
                            a.haptic(Feel.CLICK)
                            dragging = true
                        }
                        motion.pointer(dxDp, dyDp, dt, s, a)
                    }
                    PadMode.TWO_FINGERS -> {
                        pendingPan += Offset(dxDp, dyDp)
                        if (spreadBefore > minSpread) {
                            pendingSpread += (spreadAfter - spreadBefore) / density
                            pendingRatio *= spreadAfter / spreadBefore
                        }
                        when (pinchOrScroll(pendingPan.getDistance(), pendingSpread)) {
                            true -> {
                                mode = PadMode.ZOOM
                                zoom.start()
                                zoom.zoom(pendingRatio)
                            }
                            false -> {
                                mode = PadMode.SCROLL
                                scrollBy(pendingPan.x, pendingPan.y, t)
                            }
                            null -> Unit
                        }
                    }
                    PadMode.SCROLL -> scrollBy(dxDp, dyDp, t)
                    PadMode.ZOOM -> if (spreadBefore > minSpread) zoom.zoom(spreadAfter / spreadBefore)
                    PadMode.SWIPE -> swipe?.move(dxDp, dyDp)
                    PadMode.NONE -> Unit
                }
            }
        } finally {
            if (dragging) a.button(Proto.BUTTON_LEFT, false)
            zoom.end()
            swipe?.end()
        }

        val quick = upTime - downTime < TAP_MAX_MS
        when {
            // Lifting the finger lets go of the button, which feels lighter than pressing it.
            dragging -> a.haptic(Feel.RELEASE)
            !moving && quick && s.tapToClick -> {
                when (maxPointers) {
                    1 -> {
                        a.click(Proto.BUTTON_LEFT)
                        a.haptic(Feel.CLICK)
                        // A tap that was itself the second of a double tap doesn't start another one.
                        motion.lastTapUp = if (dragCandidate) 0L else upTime
                        motion.lastTapPos = down.position
                    }
                    2 -> {
                        a.click(Proto.BUTTON_RIGHT)
                        a.haptic(Feel.FIRM)
                    }
                    else -> {
                        a.click(Proto.BUTTON_MIDDLE)
                        a.haptic(Feel.FIRM)
                    }
                }
            }
            mode == PadMode.SCROLL && s.scrollMomentum -> {
                val v = velocity.calculateVelocity()
                var vx = if (axis == Axis.VERTICAL) 0f else v.x
                var vy = if (axis == Axis.HORIZONTAL) 0f else v.y
                val speed = hypot(vx, vy)
                if (speed > 300f && (upTime - lastTime) < 80) {
                    val cap = MAX_FLING / speed
                    if (cap < 1f) {
                        vx *= cap
                        vy *= cap
                    }
                    motion.fling = scope.launch { fling(motion, vx, vy, AppSettings::padDirection, settings, actions) }
                }
            }
        }
    }
}

/** How far [fingers] are from their middle, on average, in pixels: before this event if [previous], otherwise after it. */
private fun spread(fingers: List<PointerInputChange>, previous: Boolean): Float {
    if (fingers.size < 2) return 0f
    fun at(c: PointerInputChange) = if (previous) c.previousPosition else c.position
    var cx = 0f
    var cy = 0f
    for (c in fingers) {
        cx += at(c).x
        cy += at(c).y
    }
    cx /= fingers.size
    cy /= fingers.size
    var sum = 0f
    for (c in fingers) sum += hypot(at(c).x - cx, at(c).y - cy)
    return sum / fingers.size
}

/** Keeps scrolling after the fingers lift, slowing down smoothly. Velocities are in dp per second. */
private suspend fun fling(
    motion: TrackpadMotion,
    startVx: Float,
    startVy: Float,
    direction: (AppSettings) -> Float,
    settings: () -> AppSettings,
    actions: () -> PointerActions,
) {
    var vx = startVx
    var vy = startVy
    var last = withFrameNanos { it }
    while (abs(vx) + abs(vy) > 40f) {
        val now = withFrameNanos { it }
        val dt = (now - last) / 1_000_000_000f
        last = now
        val s = settings()
        motion.scroll(vx * dt, vy * dt, direction(s), s, actions())
        val decay = exp(-dt * 3.2f)
        vx *= decay
        vy *= decay
    }
}
