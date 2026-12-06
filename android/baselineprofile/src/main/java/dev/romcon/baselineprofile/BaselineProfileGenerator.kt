package dev.romcon.baselineprofile

import android.graphics.Point
import androidx.benchmark.macro.MacrobenchmarkScope
import androidx.benchmark.macro.junit4.BaselineProfileRule
import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import androidx.test.uiautomator.By
import androidx.test.uiautomator.BySelector
import androidx.test.uiautomator.Direction
import androidx.test.uiautomator.UiSelector
import androidx.test.uiautomator.Until
import org.junit.FixMethodOrder
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith
import org.junit.runners.MethodSorters

/**
 * Records the code RomCon runs at startup and in everyday use (see README.md). Tests run in name order,
 * so the first one pairs with the test PC while its PIN (3 minutes) is still good.
 */
@RunWith(AndroidJUnit4::class)
@FixMethodOrder(MethodSorters.NAME_ASCENDING)
class BaselineProfileGenerator {
    @get:Rule
    val rule = BaselineProfileRule()

    @Test
    fun a_everydayUse() = rule.collect("dev.romcon") {
        launch()
        if (args.getString("romconHost") != null) controlPc()
        find(By.desc("Settings")).click()
        for (page in listOf("Appearance", "Mouse", "Keyboard", "Haptics", "Bottom bar", "Media controls", "Connection", "General")) {
            find(By.text("Settings"))
            val link = device.findObject(By.scrollable(true))?.scrollUntil(Direction.DOWN, Until.findObject(By.text(page)))
            (link ?: find(By.text(page))).click()
            device.wait(Until.gone(By.text("Settings")), 5_000) // the page's name replaces it
            device.findObject(By.scrollable(true))?.fling(Direction.DOWN)
            device.pressBack()
        }
        device.pressBack()
    }

    /** Also makes the startup profile, which puts this code first in the APK's DEX files. */
    @Test
    fun b_startup() = rule.collect("dev.romcon", includeInStartupProfile = true) { launch() }
}

private val args get() = InstrumentationRegistry.getArguments()

private fun MacrobenchmarkScope.find(selector: BySelector) =
    checkNotNull(device.wait(Until.findObject(selector), 5_000)) { "Not found: $selector" }

private fun MacrobenchmarkScope.launch() {
    pressHome()
    startActivityAndWait()
    find(By.text("RomCon"))
}

/** Pairs with the test PC (or opens it once saved), then uses the trackpad, the keys panel and the keyboard. */
private fun MacrobenchmarkScope.controlPc() {
    val host = args.getString("romconHost")!!
    val port = args.getString("romconPort") ?: "50505"
    val address = if (port == "50505") host else "$host:$port"
    val saved = device.findObject(By.text(address)) ?: device.findObject(By.text("On this Wi-Fi · $address"))
    if (saved != null) {
        saved.click()
    } else {
        // "Add by address" is the lowest button; its label doesn't reach UiAutomator.
        find(By.clazz("android.widget.Button"))
        device.findObjects(By.clazz("android.widget.Button")).maxBy { it.visibleBounds.bottom }.click()
        find(By.text("Add a PC"))
        device.findObjects(By.clazz("android.widget.EditText")).let { it[0].text = host; it[1].text = port }
        find(By.text("Connect")).click()
        find(By.text("PIN")) // six digits submit it
        device.findObject(By.clazz("android.widget.EditText")).text = checkNotNull(args.getString("romconPin")) { "Pass romconPin" }
    }
    find(By.textStartsWith("Connected"))

    val (w, h) = device.displayWidth to device.displayHeight
    repeat(3) {
        device.swipe(w / 4, h / 3, w * 3 / 4, h / 2, 30)
        device.swipe(w * 3 / 4, h / 2, w / 3, h / 4, 30)
    }
    device.click(w / 2, h * 2 / 5)
    val screen = device.findObject(UiSelector().packageName("dev.romcon"))
    val (l, r, near1, near2) = listOf(w * 2 / 5, w * 3 / 5, w * 9 / 20, w * 11 / 20)
    // Two-finger scroll down and up, then pinch out and in.
    screen.performTwoPointerGesture(Point(l, h / 4), Point(r, h / 4), Point(l, h / 2), Point(r, h / 2), 40)
    screen.performTwoPointerGesture(Point(l, h / 2), Point(r, h / 2), Point(l, h / 4), Point(r, h / 4), 40)
    screen.performTwoPointerGesture(Point(near1, h * 2 / 5), Point(near2, h * 2 / 5), Point(w / 5, h * 2 / 5), Point(w * 4 / 5, h * 2 / 5), 40)
    screen.performTwoPointerGesture(Point(w / 5, h * 2 / 5), Point(w * 4 / 5, h * 2 / 5), Point(near1, h * 2 / 5), Point(near2, h * 2 / 5), 40)

    find(By.desc("Shortcuts")).click()
    listOf("Keys", "F1–F12", "Media", "Shortcuts").forEach { device.findObject(By.text(it))?.click(); device.waitForIdle() }
    find(By.desc("Shortcuts")).click()
    find(By.desc("Keyboard")).click()
    Thread.sleep(500)
    device.executeShellCommand("input text hello")
    device.pressBack() // keyboard
    device.pressBack() // disconnect
    find(By.text("RomCon"))
}
