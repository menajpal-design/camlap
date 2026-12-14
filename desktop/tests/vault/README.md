# Windows vault save regression

From the repository root, with .NET 8:

```console
dotnet run --project desktop/tests/vault/VaultSmoke.csproj
```

This program uses a disposable temporary vault, not the user's Downloads. It
links production `DocumentStore.cs`. It checks legacy index and page bytes,
document ID/metadata, first save, changed/corrupt index detection, per-page and
pre-index failures, stale purge/restore guards, and abrupt process termination
before and after index publication. The synthetic tests run on Linux and
Windows. On Windows the same program additionally exercises the production
GDI+ bitmap save path, including failure on the second bitmap and reopening the
successfully saved replacement JPEG. It does not launch WinForms.

Document saves now publish new generation filenames through one same-directory
index replacement. Older page generations are retained on purpose, so a
process that has already read the preceding index can still open them. A
process interrupted before publishing can also leave unreachable new files or
a temporary index. Do not automatically clean these until there is a tested
retention and recovery protocol. Explicit permanent delete and empty-trash
publish removal before purging the affected directories. Per-file flush and
rename do not by themselves establish hard-power-loss guarantees on all
filesystems.

Backup restore now validates the v1 file and JPEGs before staging any document.
Limits: 128 MiB JSON, 96 MiB combined decoded pages, 16 MiB per JPEG, 64 MP per
image, 2,000 documents/folders, 8,000 pages total, and 500 pages per document.
Full preflight also rejects invalid path components, aliases, duplicate keys,
missing or extra payloads, oversized dimensions and unknown folder bindings.
Windows performs native JPEG decoding after structural checks; cross-platform
tests substitute only that final decoder. Neither restore nor its recovery
writes the destination settings. Imported locked documents require a locally
configured Master PIN; the source PIN is not copied. Existing IDs in the
destination index are skipped without changing their data, and occupied but
unindexed IDs are remapped to preserve those files. Existing folder metadata
takes precedence; new documents link to the existing folder with the same ID.

Restore stages and verifies complete files, moves new directories without
replacement, then publishes the complete index. Its newly added tests cover
exact counts, stale/colliding IDs, local PIN gates, unsafe paths/duplicate
keys, malformed and oversized files, per-page faults, and abrupt process
termination before and after index publication. No current pages or settings
are touched even if publish fails. An interrupted restore can leave unmatched
new files until a separate retention protocol, so retry uses a new ID rather
than guessing which unindexed directory may be deleted. Legacy exports remain
plaintext; do not import untrusted archives merely to inspect them.

Not covered: byte-for-byte preservation of externally imported originals (the
editor saves rendered JPEG copies), immutable history UI, hard power-loss on
all filesystems, complete multi-writer safety with older/external Cam Lab
versions, hardware faults, and interaction with the Windows GUI.
