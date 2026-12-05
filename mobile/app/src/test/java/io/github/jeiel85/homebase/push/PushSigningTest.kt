package io.github.jeiel85.homebase.push

import io.github.jeiel85.homebase.data.PcEntry
import io.github.jeiel85.homebase.data.PcStore
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

/** #128: an unsigned push is refused only from a PC known to sign every push. */
class PushSigningTest {
    @Test
    fun agents_from_v0_60_2_sign_every_push() {
        listOf("0.60.2", "v0.60.2", "0.60.3", "0.61.0", "0.65.5", "1.0", "0.60.2-beta+abc", " 0.70.1 ").forEach {
            assertTrue(it, PushSigning.signsEveryPush(it))
        }
        listOf("0.60.1", "0.60", "0.59.9", "0.2.0", "0.6.20").forEach {
            assertFalse(it, PushSigning.signsEveryPush(it))
        }
    }

    @Test
    fun an_unknown_or_unreadable_version_is_not_taken_as_signing() {
        listOf(null, "", "  ", "dev", "v", "x0.65.5", "0..1").forEach {
            assertFalse(it.toString(), PushSigning.signsEveryPush(it))
        }
    }

    @Test
    fun the_mac_is_required_for_approvals_when_present_and_from_signing_pcs() {
        // An ordinary unsigned push from a PC whose version isn't known, or older: heard as before.
        assertFalse(PushSigning.macRequired(hasMac = false, isApproval = false, agentVersion = null))
        assertFalse(PushSigning.macRequired(hasMac = false, isApproval = false, agentVersion = "0.59.0"))
        // The same from a PC known to sign every push: it can only be another PC's.
        assertTrue(PushSigning.macRequired(hasMac = false, isApproval = false, agentVersion = "0.65.5"))
        // Approval prompts always need it, and a MAC that is there must be right, whatever the version.
        assertTrue(PushSigning.macRequired(hasMac = false, isApproval = true, agentVersion = null))
        assertTrue(PushSigning.macRequired(hasMac = true, isApproval = false, agentVersion = null))
    }

    private fun pc(id: String, version: String? = null) =
        PcEntry(id, "PC-$id", emptyList(), "dev-$id", "t", agentVersion = version)

    @Test
    fun the_version_a_pc_reports_is_kept_and_only_saved_when_it_changed() {
        val before = listOf(pc("A"), pc("B", "0.65.0"))
        val after = PcStore.versioned(before, "A", " 0.65.5 ")!!
        assertEquals("0.65.5", after.single { it.pcId == "A" }.agentVersion)
        assertEquals(before[1], after.single { it.pcId == "B" })
        assertNull(PcStore.versioned(after, "A", "0.65.5"))
        assertNull(PcStore.versioned(after, "A", " "))
        assertNull(PcStore.versioned(after, "C", "0.65.5"))
    }

    @Test
    fun pairing_again_keeps_the_version_last_seen() {
        val list = listOf(pc("A", "0.65.5"))
        assertEquals("0.65.5", PcStore.upserted(list, pc("A")).single().agentVersion)
        assertEquals("0.66.0", PcStore.upserted(list, pc("A", "0.66.0")).single().agentVersion)
        assertNull(PcStore.upserted(emptyList(), pc("A")).single().agentVersion)
    }
}
