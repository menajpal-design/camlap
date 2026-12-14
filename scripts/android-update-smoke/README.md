# Android in-place source APK update smoke (QA only)

This diagnostic does not test Android production ARM releases or the real
release signer. Build exact old main
`e0432c2755f7df89b9bc8959776ee0392005021d` and verified candidate
`32d45f068ca8a0c115fea630e1cc526347e57ec7` in **different clean worktrees**.
Both publish code 7, name 6.85.2, ARM-only and the same `com.camlab.studio`
application ID. The explicit opt-in debug init changes only locally generated
APK version codes to 70001 and 70002, ABI to x86_64, and signing to the **same**
temporary diagnostic signer. It refuses other tasks/projects and the build
helper destroys the temporary key on exit. Cam Lab sources, release signing,
shipping ABIs/dependencies and normal Gradle behavior are not changed.

## Run

Fresh disposable hosted KVM emulator, official AOSP Android API 35 x86_64,
en-US picker, portrait/default font size, unlocked, no previously installed
Cam Lab or user data. Require official SDK ADB/emulator/platform 34/BTools
36.0.0, Gradle 8.7/JDK 17, 3 GiB+ additional build space and a disposable
AVD. The already-verified [actual app UI smoke](https://github.com/menajpal-design/camlap/actions/runs/49392953273)
is reused **only** by its exact helper source SHA. Test-model files are not
needed by the observed workflows here; both use the existing dependency setup.

```sh
qa=scripts/android-update-smoke
old=/tmp/camlab-update-old
new=/tmp/camlab-update-new
out=/tmp/camlab-update-apks
helper=/tmp/camlab-update-approved-ui.py
git fetch origin e0432c2755f7df89b9bc8959776ee0392005021d \
  32d45f068ca8a0c115fea630e1cc526347e57ec7 \
  3c2ab6addd23cd01105f2330b00ebc3bddc57e6a
git worktree add --detach "$old" e0432c2755f7df89b9bc8959776ee0392005021d
git worktree add --detach "$new" 32d45f068ca8a0c115fea630e1cc526347e57ec7
git show 3c2ab6addd23cd01105f2330b00ebc3bddc57e6a:scripts/android-apk-smoke/smoke.py > "$helper"
echo "90c00ca53c492bed166e28d587bd1e0b131b19d3be145b1e3f37f20bece300df  $helper" | sha256sum -c
CAMLAB_DISPOSABLE_EMULATOR_QA=1 bash "$qa/build.sh" "$old" "$new" "$out"
python3 "$qa/migration.py" --self-test

# First boot a throwaway AVD with -accel on -no-window -no-snapshot -wipe-data.
timeout 480 python3 "$qa/migration.py" --disposable-emulator \
  --serial emulator-5554 --baseline "$out/baseline.apk" --candidate "$out/candidate.apk" \
  --approved-helper "$helper" --evidence /tmp/camlab-update-evidence
```

Assert actual x86_64 engine libraries, ordered codes and same diagnostic signer
before touching the emulator. A different package, signing certificate or
missing library is a QA build failure. Never use a personal emulator or
phone, normal release APK, uninstall/clear between old and candidate, or
`adb install -d`. The smoke sets airplane mode, disables Wi-Fi and data,
requires no active default network, uses app-owned accessibility resources
and checks app process and crash/ANR logs.

1. Open the ordinary old PDF chooser. Import, rename and save two generated
   PDFs using the actual editor UI. They have two and three pages with unique
   aspect ratios, which allow an independent check of legacy page order.
   No fixture writes via `run-as`.
2. Stop baseline. Read `files/camlab_docs.json` and ordered JPEGs under
   `files/docs/<id>/` via read-only `run-as`. Verify two distinct IDs,
   exact titles/order, timestamps, default folder/tags/unlocked/untrashed
   flags, ordered names, correct page geometry, lengths and SHA. Check both
   source Downloads PDFs separately: old PDF import stores raster JPEGs,
   **not** a private text-preserving original PDF.
3. Execute only `adb install -r` with candidate. Require same UID and
   first-install time, newer diagnostic version and exact snapshot after
   install and after cold launch. Open both titles and traverse all pages
   in candidate offline. Recheck snapshots and both source PDFs, and fail
   on missing control, unsupported UI or any evidence mismatch.
4. Only after checks/failure teardown, remove the generated Downloads files
   and uninstall the disposable QA app, via the approved helper cleanup.
   The before/after metadata reports and logs stay on the disposable runner;
   nothing is uploaded automatically. Dispose of the AVD instead of trying
   to restore its original global settings.

Covered: these two unlocked old-source imports and unchanged basic metadata.
Not covered: actual already-installed released APK / shipping signature,
ARM or native bridge behavior, production signing/version upgrade, locked
files or master PIN, nondefault folders/tags/trash, damaged indexes, backup
migration, raw originals held only in scanner staging, and broad library
migration. Old/candidate UI behavior on this exact pair requires the hosted
emulator run. Passing local Python/shell checks alone is not update evidence.
