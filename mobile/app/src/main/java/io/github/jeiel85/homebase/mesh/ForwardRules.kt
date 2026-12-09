package io.github.jeiel85.homebase.mesh

/**
 * Which apps this phone leaves out of forwarding by default, and how busy each app is (DECISIONS M-28, M-96).
 *
 * Every notification forwarded to a PC becomes a push to each of that PC's other phones, and the push server (ntfy.sh)
 * turns pushes away once the phones get too many in a day (counted per phone network, so phones on one Wi-Fi share it) —
 * clipboard text and files from the PC then wait too. So apps that post a lot
 * and are rarely worth reading elsewhere start out excluded, and turning a busy app on warns first.
 */
internal object ForwardRules {
    /** Bumped when [DEFAULT_EXCLUDED] gains apps, so a phone that already chose apps gets the new ones once. */
    const val DEFAULTS_VERSION = 2

    /** A day with this many notifications from one app makes it busy enough to warn about. */
    const val BUSY_PER_DAY = 50

    /**
     * Left out until the user says otherwise: authenticators and password managers (codes must not travel), and
     * phone-mirroring apps that would echo PC notifications back to the PC.
     */
    private val PRIVATE_OR_ECHO: Set<String> = setOf(
        "com.google.android.apps.authenticator2",
        "com.azure.authenticator",
        "com.authy.authy",
        "com.x8bit.bitwarden",
        "com.agilebits.onepassword",
        "com.lastpass.lpandroid",
        "keepass2android.keepass2android",
        "com.microsoft.appmanager", // Link to Windows
        "com.samsung.android.mdx",  // Samsung's Link to Windows service
        "com.android.vending",      // download progress and "app updated" chatter
    )

    /**
     * Busy and rarely worth reading on another device (v2): app stores' update and download chatter, Android's own
     * status (USB, screenshots, charging), the Google app's feed, a charging monitor. Hundreds a day between them
     * were enough to use up the push server's daily allowance.
     */
    val BUSY: Set<String> = setOf(
        "com.looker.droidify",       // Droid-ify
        "com.machiav3lli.fdroid",    // Neo Store
        "org.fdroid.fdroid",         // F-Droid
        "com.aurora.store",          // Aurora Store
        "com.android.systemui",      // 시스템 UI
        "com.google.android.googlequicksearchbox", // Google
        "biz.binarysolutions.healthybatterycharging", // 건강한 배터리 충전
    )

    val DEFAULT_EXCLUDED: Set<String> = PRIVATE_OR_ECHO + BUSY

    /**
     * The excluded set a phone keeps, brought up to [DEFAULTS_VERSION]: [stored] is what the user chose under the
     * defaults of [version], or null when they never changed anything (then the current defaults apply).
     */
    fun excluded(stored: Set<String>?, version: Int): Set<String> = when {
        stored == null -> DEFAULT_EXCLUDED
        version < 2 -> stored + BUSY
        else -> stored
    }

    /** Whether turning [packageName] on should warn first: one of [BUSY], or [perDay] notifications a day or more. */
    fun isBusy(packageName: String, perDay: Int): Boolean = packageName in BUSY || perDay >= BUSY_PER_DAY
}

/**
 * How many notifications one app posted, counted per day (an epoch day) while forwarding is on: [today] on [day] and
 * [before] on the day before it.
 */
internal data class AppRate(val day: Long, val today: Int, val before: Int) {
    /** This count with one more notification on [now]. */
    fun bump(now: Long): AppRate = when (now) {
        day -> copy(today = today + 1)
        day + 1 -> AppRate(now, 1, today)
        else -> AppRate(now, 1, 0)
    }

    /** Notifications a day as of [now]: the busier of yesterday and today so far, 0 when the count is older. */
    fun perDay(now: Long): Int = when (now) {
        day -> maxOf(today, before)
        day + 1 -> today
        else -> 0
    }

    companion object {
        fun first(now: Long) = AppRate(now, 1, 0)
    }
}
