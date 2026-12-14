# Cam Lab Android: offline UI refresh

The Android layout uses Cam Lab's existing branding and source code. The navigation follows a scanner-first workflow: documents, local files, camera, tools and settings. The gallery, PDF import, ID, photo and OCR shortcuts all open the existing local features. Local backup/export and restore remain available; the Android app does not ask for storage access at startup or enable Android automatic app backup.

## Manual acceptance checklist

1. Open a fresh install with airplane mode on. Verify that there is no sign-in, sync prompt, or startup permissions dialog.
2. From the empty document state choose **প্রথম স্ক্যান করুন**. Grant the camera permission, take a photo, adjust the crop, choose a filter, save the scan, and reopen it in Documents.
3. Deny camera permission once on a fresh install. Return to Documents and verify that an image and a PDF can still be imported using the system pickers.
4. Check single and batch camera controls, including mode carousel selection, and test the editor's page grid and share menu.
5. Open the Files, Tools and Settings tabs; verify local folders, PDF tools, OCR, ID cards, and local backup export/restore.
6. Check Bengali labels at increased font size and verify navigation and scan buttons with TalkBack. Check that rotation/activity recreation restores the selected tab.
7. Verify that Web and Desktop builds still use their unchanged source trees.

This is a UI/navigation refresh of existing flows. It does not add searchable Android PDFs, automatic shutter, or new OCR/Office conversion behavior.
