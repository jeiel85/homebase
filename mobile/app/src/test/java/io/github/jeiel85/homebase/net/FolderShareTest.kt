package io.github.jeiel85.homebase.net

import io.github.jeiel85.homebase.push.PushEndpointsUpdate
import io.github.jeiel85.homebase.push.WebPush
import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.File
import java.math.BigInteger
import java.security.KeyFactory
import java.security.KeyPair
import java.security.interfaces.ECPrivateKey
import java.security.spec.ECPrivateKeySpec

/**
 * DECISIONS M-82: PC folders kept on this phone. Opens the PC's answers and the `folder` push, which the .NET
 * FolderGoldenTests seal with the clipboard key of `clip-key.v1.json`, and seals this phone's pull to the very text of
 * `folder-pull.v1.json`.
 */
class FolderShareTest {

    private fun fixture(name: String) = File("../../docs/mobile-protocol/$name").readText(Charsets.UTF_8)

    private fun clipKey(): ByteArray {
        val uaPublic = WebPush.unb64url("BCVxsr7N_eNgVRqvHtD0zTZsEc6-VV-JvLexhqUzORcxaOzi6-AYWXvTBHm4bjyPjs7Vd8pZGH6SRpkNtoIAiw4")
        val uaPrivate = WebPush.unb64url("q1dXpw3UpT5VOmu_cf_v6ih07Aems3njxI-JWgLcM94")
        val pub = WebPush.publicKey(uaPublic)
        val priv = KeyFactory.getInstance("EC").generatePrivate(ECPrivateKeySpec(BigInteger(1, uaPrivate), pub.params)) as ECPrivateKey
        val answer = JSONObject().put("schema", 1).put("pub", JSONObject(fixture("clip-key.v1.json")).getString("pcPublic")).toString()
        return ClipKeyAgreement(KeyPair(pub, priv)).finish(answer)!!
    }

    private fun envelope(name: String) = ClipEnvelope.parse(fixture(name))!!

    private val folderId = "3a4b5c6d7e8f90a1b2c3d4e5f6a7b8c9"
    private val transferId = "0c1d2e3f405162738495a6b7c8d9eafb"

    @Test
    fun the_listing_opens() {
        val listing = FolderListing.open(clipKey(), envelope("folder-listing.v1.json"))!!
        assertEquals(listOf(FolderSummary(folderId, "업무 자료")), listing.folders)
    }

    @Test
    fun a_page_opens_with_its_cursor() {
        val page = FolderPage.open(clipKey(), envelope("folder-page.v1.json"), folderId)!!
        assertEquals(1764572400000L, page.scannedAt)
        assertEquals(
            listOf(
                FolderEntry("", "읽어 보기.txt", 1234, 1764500000000),
                FolderEntry("2026/11월 회의", "회의록 \"최종\".docx", 52_311, 1764400000000),
                FolderEntry("2026/11월 회의", "screen.png", 0, 1764300000000),
            ),
            page.entries,
        )
        assertEquals("1764572400000-3", page.next)
        assertEquals(1, page.skipped)
        assertEquals("2026/11월 회의/screen.png", page.entries[2].key)
        // Another folder's id: not this folder's page.
        assertNull(FolderPage.open(clipKey(), envelope("folder-page.v1.json"), "00000000000000000000000000000000"))
    }

    @Test
    fun the_pull_seals_to_the_fixture_byte_for_byte() {
        val request = FolderPullRequest(
            folderId,
            listOf(FolderFileRef("", "읽어 보기.txt"), FolderFileRef("2026/11월 회의", "회의록 \"최종\".docx")),
        )
        val sealed = request.seal(clipKey(), ByteArray(ClipCrypto.NONCE_BYTES) { (0xa0 + it).toByte() })
        val expected = JSONObject(fixture("folder-pull.v1.json"))
        assertEquals(expected.getString("id"), sealed.id)
        assertEquals(expected.getString("nonce"), sealed.nonce)
        assertEquals(expected.getString("data"), sealed.data)
        assertEquals(expected.toMap(), sealed.toJson().toMap())
    }

    @Test
    fun the_pull_answer_names_the_transfer() {
        assertEquals(transferId, FolderPullResult.open(clipKey(), envelope("folder-pulled.v1.json"))!!.transfer)
    }

    @Test
    fun the_folder_push_opens_and_is_told_apart() {
        val plain = fixture("push-folder.v1.json")
        assertEquals(FolderProtocol.PUSH_KIND, PushEndpointsUpdate.kindOf(plain))
        assertNull(ClipPush.parse(plain)) // not a clipboard push
        assertFalse(JSONObject(plain).has("title")) // an older app drops it
        val push = ClipPush.parse(plain, FolderProtocol.PUSH_KIND)!!
        assertEquals("6f1c0d2e9b8a4c7d", push.pcId)
        assertEquals(FolderNotice(folderId, "업무 자료"), FolderNotice.open(clipKey(), push))
    }

    @Test
    fun another_key_opens_nothing() {
        val other = ByteArray(32) { 7 }
        assertNull(FolderListing.open(other, envelope("folder-listing.v1.json")))
        assertNull(FolderPage.open(other, envelope("folder-page.v1.json"), folderId))
        assertNull(FolderPullResult.open(other, envelope("folder-pulled.v1.json")))
        assertNull(FolderNotice.open(other, ClipPush.parse(fixture("push-folder.v1.json"), FolderProtocol.PUSH_KIND)!!))
    }

    @Test
    fun the_app_says_it_keeps_folders() {
        assertTrue(io.github.jeiel85.homebase.push.PushSubscription.FEATURES.contains(FolderProtocol.FEATURE))
    }

    @Test
    fun paths_from_the_pc_are_checked_again() {
        assertEquals(emptyList<String>(), FolderPaths.segments(""))
        assertEquals(listOf("2026", "11월 회의"), FolderPaths.segments("2026/11월 회의"))
        for (bad in listOf("/a", "a/", "a//b", "a/../b", "./a", "a\b", "C:", "a/\u0001b", "a/ ")) {
            assertNull(bad, FolderPaths.segments(bad))
        }
        assertEquals(16, FolderPaths.segments((1..16).joinToString("/") { "d$it" })!!.size)
        assertNull(FolderPaths.segments((1..17).joinToString("/") { "d$it" }))
        assertFalse(FolderPaths.isValidName(".."))
        assertFalse(FolderPaths.isValidName("a/b"))
        assertFalse(FolderPaths.isValidName(""))
        assertTrue(FolderPaths.isValidName("회의록 \"최종\".docx"))
    }

    @Test
    fun cursors_go_into_the_url_as_they_are() {
        assertTrue(FolderPage.isCursor("1764572400000-3"))
        assertFalse(FolderPage.isCursor("a&b=c"))
        assertFalse(FolderPage.isCursor(""))
    }
}
