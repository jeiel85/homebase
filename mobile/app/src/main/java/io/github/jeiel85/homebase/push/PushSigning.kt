package io.github.jeiel85.homebase.push

/**
 * When a push must carry its PC's MAC ([PushMessage.mac]) to be shown (#128).
 *
 * Every paired PC shares this phone's WebPush keys, so the MAC — keyed with the token this phone holds for that PC — is
 * what tells a PC's own push from one another PC worded in its name. The Agent signs every push since [SIGNS_SINCE];
 * once this phone knows a PC runs that or newer, an unsigned push under its name can't be that PC's. A PC whose version
 * isn't known yet (not reached since this phone stored versions) or is older is still heard unsigned, except for
 * approval prompts, which always needed the MAC (DECISIONS M-48).
 */
object PushSigning {
    /** The first Agent version that signs every push. */
    val SIGNS_SINCE = listOf(0, 60, 2)

    fun macRequired(hasMac: Boolean, isApproval: Boolean, agentVersion: String?): Boolean =
        hasMac || isApproval || signsEveryPush(agentVersion)

    /** True when [agentVersion] ("0.65.5", "v0.65.5", "0.65.5-beta+abc") is [SIGNS_SINCE] or newer; false when unreadable. */
    fun signsEveryPush(agentVersion: String?): Boolean {
        val parts = numbers(agentVersion) ?: return false
        for (i in SIGNS_SINCE.indices) {
            val have = parts.getOrElse(i) { 0 }
            if (have != SIGNS_SINCE[i]) return have > SIGNS_SINCE[i]
        }
        return true
    }

    /** The leading dotted numbers of a version ("v0.65.5-beta" → [0, 65, 5]); null when it doesn't start with one. */
    private fun numbers(version: String?): List<Int>? {
        val core = version?.trim()?.removePrefix("v")?.removePrefix("V")?.takeWhile { it.isDigit() || it == '.' }
            ?: return null
        val parts = core.split('.').takeWhile { it.isNotEmpty() }
        if (parts.isEmpty()) return null
        return parts.map { it.toIntOrNull() ?: return null }
    }
}
