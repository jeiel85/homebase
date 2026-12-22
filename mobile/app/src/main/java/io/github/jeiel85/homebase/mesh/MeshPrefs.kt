package io.github.jeiel85.homebase.mesh

import android.content.Context
import android.os.SystemClock
import org.json.JSONArray
import org.json.JSONObject
import java.time.LocalDate

/**
 * The phone side of sharing with other devices (DECISIONS M-27, M-28, M-96): whether this phone forwards
 * its notifications to the PCs, which apps it leaves out, which apps it has seen (so the user
 * can leave one out after the fact) and how many notifications each posts a day.
 */
class MeshPrefs(context: Context) {
    private val prefs = context.applicationContext.getSharedPreferences(NAME, Context.MODE_PRIVATE)

    /** Off until the user turns it on: reading every notification is a big permission. */
    fun forwardEnabled(): Boolean = prefs.getBoolean(KEY_FORWARD, false)

    fun setForwardEnabled(on: Boolean) = prefs.edit().putBoolean(KEY_FORWARD, on).apply()

    /** Apps left out; a phone that chose apps before the defaults grew gets the new defaults once (M-96). */
    @Synchronized
    fun excluded(): Set<String> {
        val stored = prefs.getStringSet(KEY_EXCLUDED, null)?.toSet()
        val version = prefs.getInt(KEY_DEFAULTS, 1)
        val current = ForwardRules.excluded(stored, version)
        if (stored != null && version < ForwardRules.DEFAULTS_VERSION) save(current)
        return current
    }

    @Synchronized
    fun setExcluded(packageName: String, excluded: Boolean) {
        val now = excluded()
        save(if (excluded) now + packageName else now - packageName)
    }

    private fun save(excluded: Set<String>) {
        prefs.edit()
            .putStringSet(KEY_EXCLUDED, excluded)
            .putInt(KEY_DEFAULTS, ForwardRules.DEFAULTS_VERSION)
            .apply()
    }

    /** The unit this phone's battery current comes in, once a reading has settled it (#172). */
    internal fun currentUnit(): CurrentUnit =
        CurrentUnit.entries.firstOrNull { it.name == prefs.getString(KEY_CURRENT_UNIT, null) } ?: CurrentUnit.UNKNOWN

    internal fun setCurrentUnit(unit: CurrentUnit) = prefs.edit().putString(KEY_CURRENT_UNIT, unit.name).apply()

    /** Apps that posted a notification since forwarding was turned on, newest first (package → label). */
    fun seenApps(): List<Pair<String, String>> = synchronized(LOCK) { tally().seen }

    /** Notifications a day per seen app, as of [today] (an app not counted yet is left out). */
    fun perDay(today: Long = LocalDate.now().toEpochDay()): Map<String, Int> =
        synchronized(LOCK) { tally().rates }.mapValues { it.value.perDay(today) }

    /**
     * Records one notification from [packageName]: first in [seenApps], and one more in its count for [today].
     * Kept in memory and written only now and then ([AppTally.record]): a busy phone posts thousands a day (#170).
     */
    fun rememberApp(packageName: String, label: String, today: Long = LocalDate.now().toEpochDay()) {
        synchronized(LOCK) {
            val t = tally()
            if (t.record(packageName, label, today, SystemClock.elapsedRealtime())) write(t)
        }
    }

    /** Writes what [rememberApp] counted since the last write (the listener is going away). */
    fun flush() {
        synchronized(LOCK) { cached?.takeIf { it.dirty }?.let(::write) }
    }

    private fun tally(): AppTally = cached ?: AppTally(readSeen(), readRates()).also { cached = it }

    private fun write(t: AppTally) {
        val seen = JSONArray()
        t.seen.forEach { (p, l) -> seen.put(JSONObject().put("p", p).put("l", l)) }
        val rates = JSONObject()
        t.rates.forEach { (p, r) -> rates.put(p, JSONArray().put(r.day).put(r.today).put(r.before)) }
        prefs.edit().putString(KEY_SEEN, seen.toString()).putString(KEY_RATES, rates.toString()).apply()
        t.written(SystemClock.elapsedRealtime())
    }

    private fun readSeen(): List<Pair<String, String>> {
        val raw = prefs.getString(KEY_SEEN, null) ?: return emptyList()
        return try {
            val arr = JSONArray(raw)
            (0 until arr.length()).mapNotNull { i ->
                arr.optJSONObject(i)?.let { it.optString("p") to it.optString("l") }
            }
        } catch (_: Exception) {
            emptyList()
        }
    }

    private fun readRates(): Map<String, AppRate> {
        val raw = prefs.getString(KEY_RATES, null) ?: return emptyMap()
        return try {
            val obj = JSONObject(raw)
            obj.keys().asSequence().mapNotNull { p ->
                obj.optJSONArray(p)?.takeIf { it.length() == 3 }?.let { a ->
                    p to AppRate(a.getLong(0), a.getInt(1), a.getInt(2))
                }
            }.toMap()
        } catch (_: Exception) {
            emptyMap()
        }
    }

    companion object {
        private const val NAME = "homebase.mesh"
        private const val KEY_FORWARD = "forward"
        private const val KEY_EXCLUDED = "excluded"
        /** The [ForwardRules.DEFAULTS_VERSION] the stored exclusions are under (missing: 1). */
        private const val KEY_DEFAULTS = "excludedDefaults"
        private const val KEY_SEEN = "seen"
        private const val KEY_CURRENT_UNIT = "currentUnit"
        /** `{package: [epochDay, today, dayBefore]}` (M-96). */
        private const val KEY_RATES = "rates"

        /** One tally for the process: the listener and the settings screen each make their own [MeshPrefs]. */
        private val LOCK = Any()
        private var cached: AppTally? = null
    }
}

/**
 * The seen apps and their day counts in memory (DECISIONS M-96, #170), with when they are worth writing: a new app in
 * the list, a new day, or [flushEveryMs] since the last write. In between, a process that dies loses at most that
 * much counting — the counts only decide whether turning an app on warns first.
 */
internal class AppTally(
    seen: List<Pair<String, String>>,
    rates: Map<String, AppRate>,
    private val flushEveryMs: Long = FLUSH_EVERY_MS,
) {
    var seen: List<Pair<String, String>> = seen
        private set
    var rates: Map<String, AppRate> = rates
        private set

    /** Counted since the last write. */
    var dirty = false
        private set
    private var writtenAt: Long? = null

    /** One notification from [packageName] on [today], at [nowMs] (a monotonic clock); true when it should be written now. */
    fun record(packageName: String, label: String, today: Long, nowMs: Long): Boolean {
        val known = seen.any { it.first == packageName }
        if (seen.firstOrNull()?.first != packageName) {
            seen = (listOf(packageName to label) + seen.filterNot { it.first == packageName }).take(MAX_SEEN)
        }
        val old = rates[packageName]
        rates = rates + (packageName to (old?.bump(today) ?: AppRate.first(today)))
        if (rates.size > MAX_RATES) trimRates()
        dirty = true
        val last = writtenAt
        return !known || (old != null && old.day != today) || last == null || nowMs - last !in 0 until flushEveryMs
    }

    /**
     * Counts outlive the seen list (#170): a busy app pushed off it by thirty others still warns when it is turned on
     * again. Past [MAX_RATES] the apps quiet the longest go, never one in the list.
     */
    private fun trimRates() {
        val listed = seen.mapTo(HashSet()) { it.first }
        val gone = rates.entries.filter { it.key !in listed }.sortedBy { it.value.day }
            .take(rates.size - MAX_RATES).mapTo(HashSet()) { it.key }
        rates = rates.filterKeys { it !in gone }
    }

    fun written(nowMs: Long) {
        dirty = false
        writtenAt = nowMs
    }

    companion object {
        const val MAX_SEEN = 30
        const val MAX_RATES = 150
        const val FLUSH_EVERY_MS = 5 * 60_000L
    }
}
