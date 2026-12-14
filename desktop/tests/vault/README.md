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

Not covered: byte-for-byte preservation of the externally imported original
(the editor still saves rendered JPEG copies), immutable history UI,
transactional backup import and collision/path validation, settings or complete
multi-writer safety with older versions of Cam Lab, live hardware faults, and
launching/interacting with the Windows UI. The regression checks a stale
legacy restore is refused before files change; it does not certify that other
backups can be restored safely.
