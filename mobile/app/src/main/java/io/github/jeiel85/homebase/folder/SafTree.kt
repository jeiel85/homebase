package io.github.jeiel85.homebase.folder

import android.content.ContentResolver
import android.content.Context
import android.content.Intent
import android.net.Uri
import android.os.StatFs
import android.provider.DocumentsContract
import android.provider.DocumentsContract.Document
import java.io.IOException
import java.io.InputStream
import java.io.OutputStream

/** A document in the picked folder. */
data class SafDoc(val id: String, val name: String, val size: Long, val mtime: Long, val isDir: Boolean)

/**
 * The folder the user picked for a kept PC folder (DECISIONS M-82): Storage Access Framework with a persisted grant, so no
 * storage permission. Plain [DocumentsContract] calls; each folder's children are read once per run and kept.
 */
class SafTree(context: Context, val treeUri: Uri) {
    private val resolver: ContentResolver = context.applicationContext.contentResolver
    private val rootId: String = DocumentsContract.getTreeDocumentId(treeUri)

    /** Folder document id per path ("" = the picked folder). */
    private val dirs = HashMap<String, String>().apply { put("", rootId) }

    /** Children per folder document id, by name. */
    private val children = HashMap<String, MutableMap<String, SafDoc>>()

    /** The file [name] in folder [path] as it is now; null when either isn't there. */
    fun file(path: String, name: String): SafDoc? {
        val dirId = dirId(path, create = false) ?: return null
        return list(dirId)[name]?.takeIf { !it.isDir }
    }

    /** Whether [name] is taken (file or folder) in [path]. */
    fun taken(path: String, name: String): Boolean {
        val dirId = dirId(path, create = false) ?: return false
        return name in list(dirId)
    }

    /** The folder for [path], made when [create]; null when missing (or not makeable). */
    fun dirId(path: String, create: Boolean): String? {
        dirs[path]?.let { return it }
        val segments = io.github.jeiel85.homebase.net.FolderPaths.segments(path) ?: return null
        var id = rootId
        var sofar = ""
        for (seg in segments) {
            sofar = if (sofar.isEmpty()) seg else "$sofar/$seg"
            val known = dirs[sofar]
            if (known != null) {
                id = known
                continue
            }
            val existing = list(id)[seg]
            id = when {
                existing != null && existing.isDir -> existing.id
                existing != null -> return null // a file holds that name
                !create -> return null
                else -> {
                    val made = DocumentsContract.createDocument(resolver, docUri(id), Document.MIME_TYPE_DIR, seg)
                        ?: throw IOException("could not make folder $seg")
                    val madeId = DocumentsContract.getDocumentId(made)
                    val shown = query(madeId)?.name ?: seg
                    list(id)[shown] = SafDoc(madeId, shown, 0, 0, true)
                    if (shown != seg) return null // the provider renamed it: don't write somewhere else
                    madeId
                }
            }
            dirs[sofar] = id
        }
        return id
    }

    /** A new empty file [name] in folder [dirId]; its id and the name the provider gave it. */
    fun create(dirId: String, name: String): SafDoc {
        val uri = DocumentsContract.createDocument(resolver, docUri(dirId), "application/octet-stream", name)
            ?: throw IOException("could not create $name")
        val id = DocumentsContract.getDocumentId(uri)
        val doc = query(id) ?: SafDoc(id, name, 0, 0, false)
        list(dirId)[doc.name] = doc
        return doc
    }

    /** [append]: after what is there (a file cut off in an earlier run), else from empty. */
    fun openWrite(id: String, append: Boolean = false): OutputStream =
        resolver.openOutputStream(docUri(id), if (append) "wa" else "wt") ?: throw IOException("could not open for writing")

    fun openRead(id: String): InputStream =
        resolver.openInputStream(docUri(id)) ?: throw IOException("could not open for reading")

    /** Renames [doc] in folder [dirId] to [name]; the document as it is afterwards (its id may change). */
    fun rename(dirId: String, doc: SafDoc, name: String): SafDoc {
        val renamed = DocumentsContract.renameDocument(resolver, docUri(doc.id), name)
        val id = renamed?.let { DocumentsContract.getDocumentId(it) } ?: doc.id
        val now = query(id) ?: throw IOException("renamed file is gone")
        val kids = list(dirId)
        kids.remove(doc.name)
        kids[now.name] = now
        return now
    }

    fun delete(dirId: String, doc: SafDoc): Boolean {
        val ok = try {
            DocumentsContract.deleteDocument(resolver, docUri(doc.id))
        } catch (_: Exception) {
            false
        }
        if (ok) list(dirId).remove(doc.name)
        return ok
    }

    /** The document as it is now. */
    fun query(id: String): SafDoc? {
        resolver.query(docUri(id), COLUMNS, null, null, null)?.use { c ->
            if (c.moveToFirst()) return row(c)
        }
        return null
    }

    /** Throws away half-written files a stopped run left in [dirId]. */
    fun sweepPartials(dirId: String) {
        list(dirId).values.filter { !it.isDir && FolderNames.isPartial(it.name) }.forEach { delete(dirId, it) }
    }

    private fun list(dirId: String): MutableMap<String, SafDoc> = children.getOrPut(dirId) {
        val out = HashMap<String, SafDoc>()
        resolver.query(DocumentsContract.buildChildDocumentsUriUsingTree(treeUri, dirId), COLUMNS, null, null, null)?.use { c ->
            while (c.moveToNext()) row(c).let { out[it.name] = it }
        }
        out
    }

    private fun row(c: android.database.Cursor) = SafDoc(
        id = c.getString(0),
        name = c.getString(1) ?: "",
        size = if (c.isNull(2)) 0 else c.getLong(2),
        mtime = if (c.isNull(3)) 0 else c.getLong(3),
        isDir = c.getString(4) == Document.MIME_TYPE_DIR,
    )

    private fun docUri(id: String): Uri = DocumentsContract.buildDocumentUriUsingTree(treeUri, id)

    companion object {
        private val COLUMNS = arrayOf(
            Document.COLUMN_DOCUMENT_ID,
            Document.COLUMN_DISPLAY_NAME,
            Document.COLUMN_SIZE,
            Document.COLUMN_LAST_MODIFIED,
            Document.COLUMN_MIME_TYPE,
        )

        /** Whether this app still holds read and write on [treeUri] (it is lost when the folder moves, or on reinstall). */
        fun granted(context: Context, treeUri: String?): Boolean {
            if (treeUri == null) return false
            val uri = Uri.parse(treeUri)
            return context.contentResolver.persistedUriPermissions.any { it.uri == uri && it.isReadPermission && it.isWritePermission }
        }

        /** Keeps the grant the picker gave across restarts. */
        fun keep(context: Context, uri: Uri) {
            context.contentResolver.takePersistableUriPermission(
                uri,
                Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_GRANT_WRITE_URI_PERMISSION,
            )
        }

        /** Gives the grant back when no kept folder uses [treeUri] any more (an app keeps at most 128). */
        fun release(context: Context, treeUri: String) {
            try {
                context.contentResolver.releasePersistableUriPermission(
                    Uri.parse(treeUri),
                    Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_GRANT_WRITE_URI_PERMISSION,
                )
            } catch (_: SecurityException) {
            }
        }

        /** What the picked folder's name shows as (its tree id is "primary:Download/PC자료" on most phones). */
        fun shown(treeUri: String?): String? {
            if (treeUri == null) return null
            return try {
                val id = DocumentsContract.getTreeDocumentId(Uri.parse(treeUri))
                val path = id.substringAfter(':', id)
                if (id.startsWith("primary:")) "내장 저장공간/$path" else path.ifEmpty { id }
            } catch (_: Exception) {
                null
            }
        }

        /** Free bytes on the phone's shared storage (where the picked folder normally is). */
        fun freeBytes(context: Context): Long = try {
            StatFs((context.getExternalFilesDir(null) ?: context.filesDir).path).availableBytes
        } catch (_: Exception) {
            -1
        }
    }
}
