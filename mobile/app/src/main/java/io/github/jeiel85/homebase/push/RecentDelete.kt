package io.github.jeiel85.homebase.push

/**
 * The last delete in the notification center while its "되돌리기" still stands (DECISIONS M-81, #141). The snackbar
 * offering it lives with the screen: leaving the center (back, or opening a PC) while it showed took the chance away
 * with it. The delete itself is done at once either way; this keeps, in memory for [WINDOW_MS], what it took, so the
 * center offers it again when the user comes back. Only the latest delete: a new one replaces it, as its snackbar
 * replaces the earlier one. A snackbar that ran its course on screen, or whose "되돌리기" was used, ends it ([settled]).
 */
object RecentDelete {
    /** How long after a delete coming back to the center still offers it back. */
    const val WINDOW_MS = 2 * 60_000L

    private var held: List<HistoryEntry>? = null
    private var at = 0L

    @Synchronized
    fun record(gone: List<HistoryEntry>, now: Long) {
        held = gone.takeIf { it.isNotEmpty() }
        at = now
    }

    /** What may still be put back at [now], or null; a delete past [WINDOW_MS] is forgotten. */
    @Synchronized
    fun pending(now: Long): List<HistoryEntry>? {
        val gone = held ?: return null
        if (now - at !in 0..WINDOW_MS) {
            held = null
            return null
        }
        return gone
    }

    /** The offer for [gone] ran its course or was taken: nothing to offer again (unless a newer delete replaced it). */
    @Synchronized
    fun settled(gone: List<HistoryEntry>) {
        if (held === gone) held = null
    }
}
