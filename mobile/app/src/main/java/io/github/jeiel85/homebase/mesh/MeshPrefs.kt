package io.github.jeiel85.homebase.mesh

import android.content.Context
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

    /** Apps that posted a notification since forwarding was turned on, newest first (package → label). */
    fun seenApps(): List<Pair<String, String>> {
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

    /** Notifications a day per seen app, as of [today] (an app not counted yet is left out). */
    fun perDay(today: Long = LocalDate.now().toEpochDay()): Map<String, Int> =
        rates().mapValues { it.value.perDay(today) }

    /** Records one notification from [packageName]: first in [seenApps], and one more in its count for [today]. */
    @Synchronized
    fun rememberApp(packageName: String, label: String, today: Long = LocalDate.now().toEpochDay()) {
        val list = seenApps()
        val edit = prefs.edit()
        val keep: Set<String>
        if (list.firstOrNull()?.first == packageName) {
            keep = list.mapTo(HashSet()) { it.first }
        } else {
            val next = (listOf(packageName to label) + list.filterNot { it.first == packageName }).take(MAX_SEEN)
            val arr = JSONArray()
            next.forEach { (p, l) -> arr.put(JSONObject().put("p", p).put("l", l)) }
            edit.putString(KEY_SEEN, arr.toString())
            keep = next.mapTo(HashSet()) { it.first }
        }
        // Counts follow the seen list, so they stay as small as it is.
        val rates = rates().filterKeys { it in keep }.toMutableMap()
        rates[packageName] = rates[packageName]?.bump(today) ?: AppRate.first(today)
        val obj = JSONObject()
        rates.forEach { (p, r) -> obj.put(p, JSONArray().put(r.day).put(r.today).put(r.before)) }
        edit.putString(KEY_RATES, obj.toString()).apply()
    }

    private fun rates(): Map<String, AppRate> {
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
        /** `{package: [epochDay, today, dayBefore]}` (M-96). */
        private const val KEY_RATES = "rates"
        private const val MAX_SEEN = 30
    }
}
