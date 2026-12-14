# Android migration gate: library backup is not a signing migration

The existing library stays in the same application ID, paths and format. Do not ask anyone to uninstall an existing build, clear data, or assume that a newly signed package can replace it. The historic distributed APK and its signing setup need a separate trust decision.

## Legacy v1 archive export

Cam Lab now writes the established .camlab.json v1 backup incrementally into a private staging file. Only a completed archive is offered to share. Each page is streamed in its recorded order without recompression; a missing, unreadable or incomplete page fails the whole export instead of silently producing an incomplete backup. An independent host JSON reader checks exact bytes, Bengali metadata, folders, trash and lock flags, same-time archives, and refusal without leaving a partial archive. No server is involved. The archive is not encrypted and includes locked and trashed pages; the export prompt warns accordingly.

The old import path is not yet an atomic, verified restore. The JSON export does not contain the master PIN, general preferences, or the separate exports folder. Large legacy archives may still exceed reasonable memory on restore. This is not evidence for a reinstall/key change, on-device restore, abandoned-process cleanup, or rollback across Android versions.

## Required before a reinstall or release

1. On a disposable phone or emulator, start from the last published APK and create synthetic fixtures: active and trashed folders, reordered multipage scans, Bengali metadata, an interface-locked record and separately exported PDFs.
2. Export to private removable storage, compare the archive records and page SHA-256 values, and keep the old app installed throughout qualification. Do not copy PINs or production signing credentials into an archive.
3. Qualify a size-bounded transactional legacy restore: refuse incomplete inputs; keep destination documents, existing settings and the index untouched on any failure; verify order and image bytes, lock handling and repeat import behavior. Use synthetic fixtures until the flow passes.
4. Qualify both clean install and the intended compatibility/migration flow on supported API levels, including interrupted I/O and low space. Verify signing certificate and package identity for the exact release candidate; unsafe historical credentials must not be used to claim a secure update.
5. Publish migration directions only after the tested path is known. Keep trusted backups and exported files until the new installation is independently verified.

## Saved pages and the index

Standard editor saves now create a uniquely named set of rendered pages and publish the index only once every new page has been written and synced. A failed encoder or index write leaves the previous page references intact and retains the edit screen. A successful edit keeps the previous image bytes on disk without exposing them as an undo stack; storage use can increase. Permanent deletion in Trash still requires a user action, and removes page bytes only after the index update. The host checks index byte preservation during simulated partial writes and refused renames; low-space Android, crash/reboot, legacy restore, and older process-instance migration still need verification.
