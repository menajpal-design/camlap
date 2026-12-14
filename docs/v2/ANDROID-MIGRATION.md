# Android migration gate: library backup is not a signing migration

The existing library stays in the same application ID, paths and format. Do not ask anyone to uninstall an existing build, clear data, or assume that a newly signed package can replace it. The historic distributed APK and its signing setup need a separate trust decision.

## Legacy v1 archive export

Cam Lab now writes the established .camlab.json v1 backup incrementally into a private staging file. Only a completed archive is offered to share. Each page is streamed in its recorded order without recompression; a missing, unreadable or incomplete page fails the whole export instead of silently producing an incomplete backup. An independent host JSON reader checks exact bytes, Bengali metadata, folders, trash and lock flags, same-time archives, and refusal without leaving a partial archive. No server is involved. The archive is not encrypted and includes locked and trashed pages; the export prompt warns accordingly.

The backup does not contain the master PIN, general preferences, separate exports, or older page generations. A scoped legacy restore path accepts the existing version-one JSON format up to 12 MiB. It bounds the archive, checks the expected Cam Lab fields and complete ordered JPEG payloads, creates copies with unique IDs on existing-ID collisions, preserves the lock/trash flags, stages all images before publishing a new index, and removes its own staged writes if that update fails. A master PIN must already be set on the destination to import locked records; it is never copied from a file. Both the export message and restore picker expose the 12 MiB restore limit. Legacy backups corrupted by missing pages and archives above the limit are refused without partial import. Duplicate imports intentionally create copies, not overwrites.

A host test checks production staging, exact bytes, bounded malformed input, duplicate names, destination collisions, and rollback when index publication fails. Full Android application restore, larger/older archives, power loss during a multi-file commit and storage cleanup remain unverified. Neither this slice nor a passing APK build is evidence for safe reinstall or signing migration.

## Required before a reinstall or release

1. On a disposable phone or emulator, start from the last published APK and create synthetic fixtures: active and trashed folders, reordered multipage scans, Bengali metadata, an interface-locked record and separately exported PDFs.
2. Export to private removable storage, compare the archive records and page SHA-256 values, and keep the old app installed throughout qualification. Do not copy PINs or production signing credentials into an archive.
3. Qualify the bounded restore on Android end to end: confirm incomplete inputs are refused; verify existing settings and the index on any failure; check real page order and image bytes, lock handling and repeat import behavior. Add a verified migration path for larger libraries. Use synthetic fixtures until the flow passes.
4. Qualify both clean install and the intended compatibility/migration flow on supported API levels, including interrupted I/O and low space. Verify signing certificate and package identity for the exact release candidate; unsafe historical credentials must not be used to claim a secure update.
5. Publish migration directions only after the tested path is known. Keep trusted backups and exported files until the new installation is independently verified.

## Saved pages and the index

Standard editor saves now create a uniquely named set of rendered pages and publish the index only once every new page has been written and synced. A failed encoder or index write leaves the previous page references intact and retains the edit screen. A successful edit keeps the previous image bytes on disk without exposing them as an undo stack; storage use can increase. Permanent deletion in Trash still requires a user action, and removes page bytes only after the index update. The host checks index byte preservation during simulated partial writes and refused renames; low-space Android, crash/reboot, end-to-end legacy restore, and older process-instance migration still need verification.

### Exact-source offline update gate (diagnostic)

[Hosted API 35 x86_64 emulator run 49396038159](https://github.com/menajpal-design/camlap/actions/runs/49396038159) passed. The QA runner built the exact old source `e0432c2755f7df89b9bc8959776ee0392005021d` and candidate `32d45f068ca8a0c115fea630e1cc526347e57ec7` as diagnostic APKs with one disposable signer and ordered diagnostic version codes. The old app's actual UI imported and named two distinct two- and three-page synthetic PDFs. The upgrade used only `adb install -r`: the app retained the UID and first install time, the exact index and ordered page JPEGs, and both original Downloads PDFs. The candidate opened both old documents and their pages offline without a sampled app crash or ANR. The [reproduction scripts and limitations](https://github.com/menajpal-design/camlap/tree/eb2ca09b71e12a88a66a1c0981a963f3d17606a1/scripts/android-update-smoke) are maintained in a QA-only branch; it publishes no APK. This does not cover the actual released signer/ARM binaries, real-phone package migration, locked records, or all old libraries.
