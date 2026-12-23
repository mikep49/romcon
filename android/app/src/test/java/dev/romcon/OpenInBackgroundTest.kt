package dev.romcon

import dev.romcon.net.openInBackground
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.cancelAndJoin
import kotlinx.coroutines.launch
import kotlinx.coroutines.runBlocking
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.Closeable
import java.io.IOException
import java.util.concurrent.CountDownLatch

class OpenInBackgroundTest {
    private class Connection : Closeable {
        @Volatile var closed = false

        override fun close() {
            closed = true
        }
    }

    @Test
    fun leavesTheConnectionOpenForTheCaller() = runBlocking {
        val connection = Connection()
        assertEquals("welcome", openInBackground<Connection, String> { keep -> keep(connection); "welcome" })
        assertFalse(connection.closed)
    }

    /** The phone left the screen while it was still connecting. */
    @Test
    fun closesTheConnectionWhenCancelledMeanwhile() = runBlocking {
        val connection = Connection()
        val opening = CountDownLatch(1)
        val cancelled = CountDownLatch(1)
        val job = launch(Dispatchers.Default) {
            openInBackground<Connection, Connection> { keep ->
                opening.countDown()
                cancelled.await()
                keep(connection)
            }
        }
        opening.await()
        job.cancel()
        cancelled.countDown()
        job.cancelAndJoin()
        assertTrue(connection.closed)
    }

    @Test
    fun closesTheConnectionWhenSigningInFails() = runBlocking {
        val connection = Connection()
        val failure = runCatching { openInBackground<Connection, Unit> { keep -> keep(connection); throw IOException("no") } }
        assertTrue(failure.exceptionOrNull() is IOException)
        assertTrue(connection.closed)
    }
}
