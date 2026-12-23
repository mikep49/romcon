package dev.romcon.media

import android.app.Activity
import android.content.Context
import android.content.Intent
import android.os.Bundle

/**
 * What the Yes button of a UAC notification opens before Android 12: nothing to see, it passes the answer on and is gone.
 * It's an activity because those versions of Android have the user unlock the phone before a notification can open one,
 * but not before a notification's button reaches a service.
 */
class UacYesActivity : Activity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        startService(UacNotifications.answer(this, UacNotifications.ACTION_YES, intent.getIntExtra(UacNotifications.EXTRA_ID, 0)))
        finish()
    }

    companion object {
        fun intent(context: Context, id: Int): Intent = Intent(context, UacYesActivity::class.java)
            .putExtra(UacNotifications.EXTRA_ID, id)
            .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_NO_ANIMATION)
    }
}
