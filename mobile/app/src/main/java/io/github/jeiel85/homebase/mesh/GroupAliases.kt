package io.github.jeiel85.homebase.mesh

import android.content.Context
import io.github.jeiel85.homebase.net.DeviceKind
import io.github.jeiel85.homebase.net.GroupAlias
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import org.json.JSONArray
import org.json.JSONObject

/**
 * The group's whole alias table as this phone last read it (DECISIONS M-95, after M-51): the names the user
 * gave devices this phone sees only through a PC — other phones and tablets, PCs not paired here — so the
 * device list shows the same name as the PCs' dashboards. The phone's own PCs keep their aliases in
 * [io.github.jeiel85.homebase.data.PcStore] ([AliasSync]); this table only shows names, it never sends any.
 * Per key the latest entry wins (the Agent's `DeviceAliasTable` rule), cleared entries included.
 */
object GroupAliases {
    private const val PREFS = "homebase.group"
    private const val KEY_ALIASES = "aliases"

    /** As the Agent: a cleared alias is remembered 90 days, entries more than a day ahead are refused, 256 at most. */
    private const val CLEARED_KEEP_MS = 90L * 24 * 3600_000
    private const val FUTURE_SLACK_MS = 24L * 3600_000
    const val MAX_ENTRIES = 256

    private val _state = MutableStateFlow<Map<String, GroupAlias>>(emptyMap())

    /** key → entry; empty until [ensureLoaded]. */
    val state: StateFlow<Map<String, GroupAlias>> = _state.asStateFlow()

    @Volatile private var loaded = false

    /** Reads the saved table once per process (off the main thread). */
    fun ensureLoaded(context: Context) {
        if (loaded) return
        synchronized(this) {
            if (loaded) return
            val saved = parse(prefs(context).getString(KEY_ALIASES, null))
            _state.update { current -> merge(current, saved, System.currentTimeMillis()) }
            loaded = true
        }
    }

    /** Takes what the group's PCs answered; true when the table changed (then it is saved). */
    fun take(context: Context, entries: Collection<GroupAlias>): Boolean {
        ensureLoaded(context)
        synchronized(this) {
            val before = _state.value
            val after = merge(before, entries, System.currentTimeMillis())
            if (after == before) return false
            _state.value = after
            prefs(context).edit().putString(KEY_ALIASES, JSONArray().apply { after.values.forEach { put(it.toJson()) } }.toString()).apply()
            return true
        }
    }

    /**
     * [table] with [incoming] merged in, both held to the Agent's rules: per key the newer entry wins
     * ([AliasSync.wins]); cleared entries older than 90 days and entries more than a day ahead go;
     * past [MAX_ENTRIES], cleared ones first, then the oldest.
     */
    fun merge(table: Map<String, GroupAlias>, incoming: Collection<GroupAlias>, now: Long): Map<String, GroupAlias> {
        val next = LinkedHashMap<String, GroupAlias>()
        for (e in table.values + incoming) {
            if (e.key.isBlank() || e.atMillis > now + FUTURE_SLACK_MS) continue
            if (e.alias == null && now - e.atMillis > CLEARED_KEEP_MS) continue
            val old = next[e.key]
            if (old == null || AliasSync.wins(e, old)) next[e.key] = e
        }
        if (next.size <= MAX_ENTRIES) return next
        return next.values
            .sortedWith(compareBy<GroupAlias>({ if (it.alias == null) 0 else 1 }, { it.atMillis }))
            .drop(next.size - MAX_ENTRIES)
            .associateBy { it.key }
    }

    /** The group key of a phone (the Agent's `GroupKeys.PhoneByName`): phones have a different id on every PC. */
    fun phoneKey(name: String, model: String?): String =
        "phone-name:" + lowerLikeAgent(name.trim()) + "|" + lowerLikeAgent((model ?: "").trim())

    /**
     * Lowercase as .NET's `ToLowerInvariant` does (#168, fixture `phone-keys.v1.json`): one character at a time by the
     * simple mapping, so no final sigma (`Σ` → `σ` anywhere) and no `İ` → `i̇` expansion — the invariant table keeps
     * U+0130 as it is. `lowercase(Locale.ROOT)` differs on both, and a key that differs misses the group's alias.
     */
    internal fun lowerLikeAgent(s: String): String = buildString(s.length) {
        var i = 0
        while (i < s.length) {
            val cp = s.codePointAt(i)
            appendCodePoint(if (cp == 0x130) cp else Character.toLowerCase(cp))
            i += Character.charCount(cp)
        }
    }

    /**
     * The alias to show for a device (the Agent's `DeviceAliasTable.Resolve`): by its [key] when the table
     * has it (a cleared entry means none), else the newest alias given a device of the same [kind] and
     * reported [name] — a PC listed by an older hub that doesn't send its `pcId`.
     */
    fun resolve(table: Map<String, GroupAlias>, key: String?, kind: String, name: String): String? {
        if (key != null) table[key]?.let { return it.alias }
        val n = name.trim().ifEmpty { return null }
        val pc = kind == DeviceKind.PC
        return table.values
            .filter { it.alias != null && it.key.startsWith("pc:") == pc && it.name.trim().equals(n, ignoreCase = true) }
            .maxByOrNull { it.atMillis }
            ?.alias
    }

    internal fun parse(json: String?): List<GroupAlias> {
        if (json.isNullOrBlank()) return emptyList()
        return try {
            val a = JSONArray(json)
            (0 until a.length()).mapNotNull { i -> (a.opt(i) as? JSONObject)?.let(GroupAlias::parse) }
        } catch (_: Exception) {
            emptyList()
        }
    }

    private fun prefs(context: Context) = context.applicationContext.getSharedPreferences(PREFS, Context.MODE_PRIVATE)
}
