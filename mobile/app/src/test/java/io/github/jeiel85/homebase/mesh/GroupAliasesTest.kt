package io.github.jeiel85.homebase.mesh

import io.github.jeiel85.homebase.net.DeviceKind
import io.github.jeiel85.homebase.net.GroupAlias
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class GroupAliasesTest {
    private val now = 1_800_000_000_000L
    private val day = 24L * 3600_000

    private fun e(key: String, alias: String?, at: Long, name: String = "Lenovo Legion Tab") = GroupAlias(key, name, alias, at)

    @Test
    fun phone_key_matches_the_agents_phone_by_name() {
        // GroupKeys.PhoneByName: trimmed, lower-cased name and model.
        assertEquals("phone-name:lenovo legion tab|lenovo tb320fc", GroupAliases.phoneKey("  Lenovo Legion Tab ", " Lenovo TB320FC"))
        assertEquals("phone-name:galaxy s24|", GroupAliases.phoneKey("Galaxy S24", null))
    }

    @Test
    fun phone_keys_match_the_shared_fixture_the_agent_reads_too() {
        // #168: the Agent's ToLowerInvariant and Kotlin's lowercase(Locale.ROOT) differ on İ and a final Σ.
        val cases = org.json.JSONObject(java.io.File("../../docs/mobile-protocol/phone-keys.v1.json").readText(Charsets.UTF_8))
            .getJSONArray("cases")
        assertTrue(cases.length() > 0)
        for (i in 0 until cases.length()) {
            val c = cases.getJSONObject(i)
            val model = if (c.isNull("model")) null else c.getString("model")
            assertEquals(c.getString("key"), GroupAliases.phoneKey(c.getString("name"), model))
        }
    }

    @Test
    fun the_newer_entry_wins_whatever_order_they_arrive_in() {
        val key = "phone-name:lenovo legion tab|lenovo tb320fc"
        val old = e(key, "탭", now - 10_000)
        val new = e(key, "Y700", now - 5_000)

        assertEquals("Y700", GroupAliases.merge(mapOf(key to old), listOf(new), now)[key]?.alias)
        assertEquals("Y700", GroupAliases.merge(mapOf(key to new), listOf(old), now)[key]?.alias)
    }

    @Test
    fun a_clearing_is_kept_so_an_older_alias_does_not_come_back() {
        val key = "phone-name:a|b"
        val cleared = e(key, null, now - day)
        val merged = GroupAliases.merge(mapOf(key to cleared), listOf(e(key, "옛 이름", now - 2 * day)), now)

        assertNull(merged.getValue(key).alias)
    }

    @Test
    fun old_clearings_and_entries_from_the_future_are_dropped() {
        val merged = GroupAliases.merge(
            emptyMap(),
            listOf(e("phone-name:old|", null, now - 91 * day), e("phone-name:ahead|", "미래", now + 2 * day), e("phone-name:ok|", "OK", now)),
            now,
        )

        assertEquals(setOf("phone-name:ok|"), merged.keys)
    }

    @Test
    fun past_the_cap_cleared_ones_go_first_then_the_oldest() {
        val many = (0 until GroupAliases.MAX_ENTRIES).map { e("phone-name:p$it|", "n$it", now - 1_000L + it) }
        val cleared = e("phone-name:gone|", null, now)

        val merged = GroupAliases.merge(emptyMap(), many + cleared + e("phone-name:new|", "new", now), now)

        assertEquals(GroupAliases.MAX_ENTRIES, merged.size)
        assertTrue("phone-name:new|" in merged)
        assertTrue("phone-name:gone|" !in merged)
        assertTrue("phone-name:p0|" !in merged)
    }

    @Test
    fun resolve_goes_by_key_then_by_kind_and_name() {
        val table = mapOf(
            "phone-name:lenovo legion tab|x" to e("phone-name:lenovo legion tab|x", "Y700", now),
            "pc:abc" to e("pc:abc", "서재 PC", now, name = "DESKTOP-1"),
            "phone-name:cleared|" to e("phone-name:cleared|", null, now, name = "Cleared"),
        )

        assertEquals("Y700", GroupAliases.resolve(table, "phone-name:lenovo legion tab|x", DeviceKind.PHONE, "Lenovo Legion Tab"))
        // A cleared entry under the key means no alias, even if another entry has the name.
        assertNull(GroupAliases.resolve(table, "phone-name:cleared|", DeviceKind.PHONE, "Lenovo Legion Tab"))
        // No key (an older hub sends no pcId): kind and name, case ignored.
        assertEquals("서재 PC", GroupAliases.resolve(table, null, DeviceKind.PC, "desktop-1"))
        // A phone never takes a PC's alias by name, and the other way round.
        assertNull(GroupAliases.resolve(table, null, DeviceKind.PHONE, "DESKTOP-1"))
        assertNull(GroupAliases.resolve(table, null, DeviceKind.PC, "Lenovo Legion Tab"))
    }

    @Test
    fun the_saved_table_reads_back() {
        val saved = """[{"key":"phone-name:a|b","name":"A","alias":"별명","at":"2026-12-09T03:00:00Z"},{"key":"pc:x","name":"X","at":"2026-12-09T03:00:00Z"},{"nokey":1}]"""

        val parsed = GroupAliases.parse(saved)

        assertEquals(listOf("별명", null), parsed.map { it.alias })
        assertEquals(emptyList<GroupAlias>(), GroupAliases.parse("not json"))
    }
}
