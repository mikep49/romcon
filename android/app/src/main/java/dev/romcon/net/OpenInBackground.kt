package dev.romcon.net

import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import java.io.Closeable
import java.util.concurrent.atomic.AtomicReference
import kotlin.coroutines.CoroutineContext

/**
 * Runs [open], which blocks, off the main thread and returns its result. It passes whatever it opens through `keep`, which
 * is closed again if the caller was cancelled while it ran: the result is lost then, and an open connection nobody knows of
 * would have the PC show a phone that has already left.
 */
suspend fun <C : Closeable, T> openInBackground(
    context: CoroutineContext = Dispatchers.IO,
    open: (keep: (C) -> C) -> T,
): T {
    val opened = AtomicReference<C?>()
    var done = false
    try {
        val result = withContext(context) {
            open { c -> c.also(opened::set) }
        }
        done = true
        return result
    } finally {
        if (!done) opened.get()?.close()
    }
}
