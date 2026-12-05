package dev.romcon.media

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.Context
import android.content.Intent
import android.graphics.drawable.Icon
import android.os.Build
import dev.romcon.MainActivity
import dev.romcon.R
import dev.romcon.net.Proto
import dev.romcon.net.UacPrompt

/**
 * A UAC prompt on the PC, shown as a notification while the app isn't, with Yes and No buttons. Yes only works
 * once the phone is unlocked, so whoever picks up a locked phone can't approve anything on the PC.
 *
 * The buttons come back to [MediaLinkService] as [ACTION_YES] and [ACTION_NO], with the prompt's id in [EXTRA_ID].
 */
internal class UacNotifications(private val context: Context) {

    companion object {
        const val ID_UAC = 3

        const val ACTION_YES = "dev.romcon.uac.YES"
        const val ACTION_NO = "dev.romcon.uac.NO"
        const val EXTRA_ID = "id"

        private const val CHANNEL_UAC = "uac"

        fun createChannel(context: Context) {
            context.getSystemService(NotificationManager::class.java).createNotificationChannel(
                NotificationChannel(CHANNEL_UAC, "UAC prompts", NotificationManager.IMPORTANCE_HIGH).apply {
                    description = "A paired PC is asking for permission to make changes (User Account Control), with Yes and No buttons"
                },
            )
        }
    }

    private val manager = context.getSystemService(NotificationManager::class.java)

    /** The prompt on show, so the same one isn't posted (and doesn't buzz) twice. */
    private var shown: UacPrompt? = null

    fun show(prompt: UacPrompt, pcName: String) {
        if (prompt == shown) return
        shown = prompt
        val title = if (prompt.answerable) "Allow changes on $pcName?" else "UAC prompt on $pcName"
        val text = when (prompt.state) {
            Proto.UAC_PASSWORD -> prompt.text + "\nIt wants a password: open RomCon to type it."
            else -> prompt.text
        }
        val builder = Notification.Builder(context, CHANNEL_UAC)
            .setSmallIcon(R.drawable.ic_stat_romcon)
            .setContentTitle(title)
            .setContentText(text.lineSequence().firstOrNull { it.isNotBlank() } ?: "")
            .setStyle(Notification.BigTextStyle().bigText(text))
            .setContentIntent(openApp())
            .setCategory(Notification.CATEGORY_STATUS)
            // On the lock screen, only that a prompt is open; what it says shows once the phone is unlocked.
            .setVisibility(Notification.VISIBILITY_PRIVATE)
            .setPublicVersion(
                Notification.Builder(context, CHANNEL_UAC)
                    .setSmallIcon(R.drawable.ic_stat_romcon)
                    .setContentTitle("UAC prompt on $pcName")
                    .setContentText("Unlock to answer it.")
                    .build(),
            )
            .setAutoCancel(true)
        if (prompt.state == Proto.UAC_ASK) builder.addAction(action("Yes", ACTION_YES, prompt.id, unlocked = true))
        if (prompt.answerable) builder.addAction(action("No", ACTION_NO, prompt.id, unlocked = false))
        manager.notify(ID_UAC, builder.build())
    }

    fun hide() {
        if (shown == null) return
        shown = null
        manager.cancel(ID_UAC)
    }

    private fun action(label: String, action: String, id: Int, unlocked: Boolean): Notification.Action {
        val intent = PendingIntent.getService(
            context,
            if (action == ACTION_YES) 1 else 2,
            Intent(context, MediaLinkService::class.java).setAction(action).putExtra(EXTRA_ID, id),
            PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT,
        )
        val builder = Notification.Action.Builder(Icon.createWithResource(context, R.drawable.ic_stat_romcon), label, intent)
        if (unlocked && Build.VERSION.SDK_INT >= 31) builder.setAuthenticationRequired(true)
        return builder.build()
    }

    private fun openApp(): PendingIntent = PendingIntent.getActivity(
        context,
        0,
        Intent(context, MainActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_SINGLE_TOP),
        PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT,
    )
}
