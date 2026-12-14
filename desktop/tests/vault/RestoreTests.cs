using System.Diagnostics;
using System.Runtime.Versioning;
using System.Text.Json;
using CamLabDesktop;

internal static class RestoreTests
{
    private const string LocalId = "sameDocumentId";
    private static readonly byte[] OriginalPage = "existing protected bytes"u8.ToArray();
    private static readonly byte[] OrphanPage = "unindexed protected bytes"u8.ToArray();
    // A synthetic 17x23 RGB JPEG, produced by Pillow. No personal document data.
    private const string JpegBase64 = "/9j/4AAQSkZJRgABAQAAAQABAAD/2wBDAAQCAwMDAgQDAwMEBAQEBQkGBQUFBQsICAYJDQsNDQ0LDAwOEBQRDg8TDwwMEhgSExUWFxcXDhEZGxkWGhQWFxb/2wBDAQQEBAUFBQoGBgoWDwwPFhYWFhYWFhYWFhYWFhYWFhYWFhYWFhYWFhYWFhYWFhYWFhYWFhYWFhYWFhYWFhYWFhb/wAARCAAXABEDASIAAhEBAxEB/8QAHwAAAQUBAQEBAQEAAAAAAAAAAAECAwQFBgcICQoL/8QAtRAAAgEDAwIEAwUFBAQAAAF9AQIDAAQRBRIhMUEGE1FhByJxFDKBkaEII0KxwRVS0fAkM2JyggkKFhcYGRolJicoKSo0NTY3ODk6Q0RFRkdISUpTVFVWV1hZWmNkZWZnaGlqc3R1dnd4eXqDhIWGh4iJipKTlJWWl5iZmqKjpKWmp6ipqrKztLW2t7i5usLDxMXGx8jJytLT1NXW19jZ2uHi4+Tl5ufo6erx8vP09fb3+Pn6/8QAHwEAAwEBAQEBAQEBAQAAAAAAAAECAwQFBgcICQoL/8QAtREAAgECBAQDBAcFBAQAAQJ3AAECAxEEBSExBhJBUQdhcRMiMoEIFEKRobHBCSMzUvAVYnLRChYkNOEl8RcYGRomJygpKjU2Nzg5OkNERUZHSElKU1RVVldYWVpjZGVmZ2hpanN0dXZ3eHl6goOEhYaHiImKkpOUlZaXmJmaoqOkpaanqKmqsrO0tba3uLm6wsPExcbHyMnK0tPU1dbX2Nna4uPk5ebn6Onq8vP09fb3+Pn6/9oADAMBAAIRAxEAPwDi6KKK/YD48KKKKACiiigAooooA//Z";
    private static readonly byte[] Jpeg = Convert.FromBase64String(JpegBase64);
    private static int _serial;

    internal static void Run(string tempRoot)
    {
        var good = LocalVault(tempRoot, setPin: true);
        var orphan = Path.Combine(good.DocsDir, "unindexed");
        Directory.CreateDirectory(orphan);
        File.WriteAllBytes(Path.Combine(orphan, "page_001.jpg"), OrphanPage);
        var existingFile = Path.Combine(good.DocsDir, "occupied-file");
        File.WriteAllBytes(existingFile, OrphanPage);
        byte[] settings = File.ReadAllBytes(good.SettingsPath);
        var path = Backup(tempRoot,
            [Doc("SAMEDOCUMENTID", "sharedFolder"), Doc("imported", "newFolder", locked: true),
                Doc("unindexed"), Doc("occupied-file")],
            [new FolderRecord { Id = "sharedFolder", Name = "Backup folder title" },
                new FolderRecord { Id = "newFolder", Name = "New folder" }]);
        var result = good.RestoreBackupCore(path, CheckFixtureDecoder);
        Need(result == new VaultRestoreResult(3, 1, 2, 1, 1), "Wrong restore, skip, remap or folder counts");
        var reopened = new DocumentStore(good.RootDir);
        Need(File.ReadAllBytes(good.SettingsPath).SequenceEqual(settings) && reopened.Settings.MasterPin == "8765",
            "Local settings or PIN changed");
        Need(reopened.Index.Documents.Count == 4 && reopened.Index.Documents.Single(d => d.Id == LocalId).Title == "Local",
            "Same-ID restore replaced local metadata");
        Need(File.ReadAllBytes(LocalFile(reopened)).SequenceEqual(OriginalPage), "Same-ID restore overwrote live page");
        Need(File.ReadAllBytes(Path.Combine(orphan, "page_001.jpg")).SequenceEqual(OrphanPage), "Unindexed directory contents overwritten");
        Need(File.ReadAllBytes(existingFile).SequenceEqual(OrphanPage), "Unindexed file overwritten");
        Need(reopened.Index.Folders.Single(f => f.Id == "SharedFolder").Name == "Destination title",
            "Same-ID folder metadata overwritten");
        var imported = reopened.Index.Documents.Single(d => d.Id == "imported");
        Need(imported.Locked && imported.FolderId == "newFolder" && imported.Tags.SequenceEqual(new[] { "restored" }) &&
            imported.Pages.Single().Brightness == 4 && imported.Pages.Single().Contrast == 5,
            "Imported lock, folder link or edit metadata lost");
        foreach (var row in reopened.Index.Documents.Where(d => d.Id != LocalId))
        {
            var jpeg = File.ReadAllBytes(Path.Combine(reopened.DocsDir, row.Id, row.Pages.Single().FileName));
            Need(jpeg.SequenceEqual(Jpeg), "Restored JPEG bytes differ from backup");
        }

        var stale = LocalVault(tempRoot);
        var concurrent = new DocumentStore(stale.RootDir);
        concurrent.RenameDocument(LocalId, "Newer local");
        string safePath = Backup(tempRoot, [Doc("new-doc")]);
        Expect<IOException>(() => stale.RestoreBackupCore(safePath, CheckFixtureDecoder), "Stale valid restore");
        Need(new DocumentStore(stale.RootDir).Index.Documents.Single().Title == "Newer local", "Stale restore overwrote index");

        var pinless = LocalVault(tempRoot);
        RejectPreserves(pinless, Backup(tempRoot, [Doc("needs-pin", locked: true)]), "Restore of a locked document without local PIN");
        var brandNew = new DocumentStore(Path.Combine(tempRoot, $"restore-empty-{++_serial}"));
        var first = brandNew.RestoreBackupCore(safePath, CheckFixtureDecoder);
        Need(first.ImportedDocuments == 1 && !File.Exists(brandNew.SettingsPath),
            "Default settings were written while importing into a fresh vault");

        // Validation runs even for input docs that would be skipped, and before staging/writing.
        var invalid = LocalVault(tempRoot);
        foreach (string name in new[] { "../bad", "C:\\bad", "/tmp/bad", "CON", "trailing.", "with space", "trailing ", "sameDocumentId\\sub" })
            RejectPreserves(invalid, Backup(tempRoot, [Doc(name)]), $"Unsafe ID {name}");
        foreach (string name in new[] { "../bad.jpg", "sub/bad.jpg", "a\\bad.jpg", "NUL.jpg", "image.jpg:side", "wrong.png", "with space.jpg", "trailing.jpg." })
        {
            var doc = Doc("unsafe-file");
            doc.Pages[0].FileName = name;
            RejectPreserves(invalid, Backup(tempRoot, [doc]), $"Unsafe page name {name}");
        }
        RejectPreserves(invalid, Backup(tempRoot, [Doc("alias"), Doc("ALIAS")]), "Case-insensitive duplicate IDs");
        var aliasPage = Doc("alias-page");
        aliasPage.Pages.Add(new DocPageRecord { FileName = "PAGE_001.JPG" });
        RejectPreserves(invalid, Backup(tempRoot, [aliasPage]), "Case-insensitive duplicate pages");
        RejectPreserves(invalid, Backup(tempRoot, [Doc("missing-folder", "nowhere")]), "Unknown folder");
        RejectPreserves(invalid, Backup(tempRoot, [Doc("unsupported")], version: 9), "Unsupported version");
        var valid = WritePayload(tempRoot, [Doc("bad-payload")]);
        var key = "bad-payload/page_001.jpg";
        var payload = JsonSerializer.Deserialize<BackupPayload>(File.ReadAllText(valid))!;
        payload.PageFilesBase64.Add("../unused.jpg", JpegBase64);
        RejectPreserves(invalid, Write(tempRoot, payload), "Unreferenced backup paths");
        payload.PageFilesBase64.Clear();
        RejectPreserves(invalid, Write(tempRoot, payload), "Missing page payload");
        payload.PageFilesBase64[key] = "not base64";
        RejectPreserves(invalid, Write(tempRoot, payload), "Invalid base64");
        payload.PageFilesBase64[key] = Convert.ToBase64String(Jpeg[..^2]);
        RejectPreserves(invalid, Write(tempRoot, payload), "Truncated JPEG");
        var overPixels = (byte[])Jpeg.Clone();
        int sof = FindSof(overPixels);
        overPixels[sof + 6] = 0x7f;
        overPixels[sof + 7] = 0xff;
        payload.PageFilesBase64[key] = Convert.ToBase64String(overPixels);
        RejectPreserves(invalid, Write(tempRoot, payload), "JPEG geometry bomb rejected before decoder");
        payload.PageFilesBase64[key] = JpegBase64;
        string json = JsonSerializer.Serialize(payload);
        RejectPreserves(invalid, WriteText(tempRoot, json.Replace("\"Version\":1", "\"Version\":1,\"version\":1")),
            "Duplicate JSON keys");
        RejectPreserves(invalid, WriteText(tempRoot, json.Replace($"\"{key}\":", $"\"{key}\":\"{JpegBase64}\",\"{key}\":")),
            "Duplicate binary payload keys");
        string tooLarge = Path.Combine(tempRoot, $"oversize-{++_serial}.json");
        using (var big = File.Create(tooLarge)) big.SetLength(DocumentStore.RestoreMaxArchiveBytes + 1L);
        RejectPreserves(invalid, tooLarge, "Oversized backup preflight");
        var overLimitPayload = new BackupPayload
        {
            Index = new VaultIndex { Documents = Enumerable.Range(0, 2001).Select(i => Doc($"too-many-{i}")).ToList() }
        };
        RejectPreserves(invalid, Write(tempRoot, overLimitPayload), "Document count limit");

        string multi = Backup(tempRoot, [Doc("new-first"), Doc("new-second")]);
        foreach (var (checkpoint, index) in new[] {
            (VaultRestoreCheckpoint.BeforePageWrite, 1),
            (VaultRestoreCheckpoint.AfterPageValidated, 1),
            (VaultRestoreCheckpoint.AfterDirectoryPromoted, 0),
            (VaultRestoreCheckpoint.BeforeIndexPublish, -1)
        })
        {
            var failed = LocalVault(tempRoot);
            SnapshotPreserved(failed, () => failed.RestoreBackupCore(multi, CheckFixtureDecoder, (point, i) =>
            {
                if (point == checkpoint && i == index) throw new IOException("Injected restore failure");
            }), checkpoint.ToString());
            var retry = new DocumentStore(failed.RootDir).RestoreBackupCore(multi, CheckFixtureDecoder);
            Need(retry.ImportedDocuments == 2, "Retry could not recover after " + checkpoint);
        }

        foreach (var phase in new[] { VaultRestoreCheckpoint.AfterDirectoryPromoted, VaultRestoreCheckpoint.AfterIndexPublished })
        {
            var target = LocalVault(tempRoot);
            byte[] oldIndex = File.ReadAllBytes(target.IndexPath);
            byte[] oldSettings = File.ReadAllBytes(target.SettingsPath);
            CrashChild(target.RootDir, multi, phase);
            var after = new DocumentStore(target.RootDir);
            Need(File.ReadAllBytes(LocalFile(after)).SequenceEqual(OriginalPage) &&
                File.ReadAllBytes(after.SettingsPath).SequenceEqual(oldSettings), "Abrupt stop changed local files or settings");
            if (phase == VaultRestoreCheckpoint.AfterIndexPublished)
            {
                Need(after.Index.Documents.Count == 3 && after.Index.Documents.Where(d => d.Id != LocalId)
                    .All(d => File.ReadAllBytes(Path.Combine(after.DocsDir, d.Id, d.Pages[0].FileName)).SequenceEqual(Jpeg)),
                    "Abrupt stop after publish exposed missing data");
            }
            else
            {
                Need(after.Index.Documents.Count == 1 && File.ReadAllBytes(after.IndexPath).SequenceEqual(oldIndex),
                    "Abrupt stop before publish changed old index");
                var retry = after.RestoreBackupCore(multi, CheckFixtureDecoder);
                Need(retry.ImportedDocuments == 2 && retry.RemappedDocumentIds == 1, "Retry did not bypass unreachable prior directory");
            }
        }

        if (OperatingSystem.IsWindows()) CheckRealWindowsRestore(tempRoot, safePath);
        Console.WriteLine("PASS: Windows backup restore preserves settings and old bytes; bounded sandboxed preflight, skip/remap, and failure/restart gates passed.");
        if (!OperatingSystem.IsWindows()) Console.WriteLine("Skipped Windows native JPEG decoder assertion; preflight/storage paths ran on this host.");
    }

    internal static void Crash(string vaultPath, string backupPath, string target)
    {
        var restore = new DocumentStore(vaultPath);
        var selected = Enum.Parse<VaultRestoreCheckpoint>(target);
        restore.RestoreBackupCore(backupPath, CheckFixtureDecoder, (point, _) =>
        {
            if (point == selected) Process.GetCurrentProcess().Kill();
        });
        throw new InvalidOperationException("A restore crash test did not reach its checkpoint.");
    }

    private static void CrashChild(string root, string backup, VaultRestoreCheckpoint checkpoint)
    {
        string executable = Environment.ProcessPath ?? throw new InvalidOperationException("Test process path missing");
        var start = new ProcessStartInfo(executable) { UseShellExecute = false };
        if (Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add(System.Reflection.Assembly.GetExecutingAssembly().Location);
        foreach (string arg in new[] { "--restore-crash", root, backup, checkpoint.ToString() })
            start.ArgumentList.Add(arg);
        using var child = Process.Start(start) ?? throw new InvalidOperationException("Crash-test child could not start");
        if (!child.WaitForExit(10_000))
        {
            child.Kill();
            child.WaitForExit();
            throw new TimeoutException("Restore crash test hung");
        }
        Need(child.ExitCode != 0, "A restore crash test did not stop abruptly");
    }

    [SupportedOSPlatform("windows")]
    private static void CheckRealWindowsRestore(string root, string backupPath)
    {
        var store = LocalVault(root);
        var result = store.RestoreBackup(backupPath);
        var imported = store.Index.Documents.Single(doc => doc.Id == "new-doc");
        using var page = DocumentStore.LoadBitmapNoLock(Path.Combine(store.DocsDir, imported.Id, imported.Pages[0].FileName));
        Need(result.ImportedDocuments == 1 && page?.Width == 17 && page.Height == 23, "Real Windows JPEG validation or readback failed");
    }

    private static DocumentStore LocalVault(string tempRoot, bool setPin = false)
    {
        string root = Path.Combine(tempRoot, $"restore-local-{++_serial}");
        var store = new DocumentStore(root);
        var doc = Doc(LocalId, "SharedFolder");
        doc.Title = "Local";
        store.Index.Documents.Add(doc);
        store.Index.Folders.Add(new FolderRecord { Id = "SharedFolder", Name = "Destination title" });
        File.WriteAllBytes(Path.Combine(store.GetDocDir(LocalId), doc.Pages[0].FileName), OriginalPage);
        store.SaveIndex();
        store.Settings.UserName = "Destination settings";
        if (setPin) store.Settings.MasterPin = "8765";
        store.SaveSettings();
        return new DocumentStore(root);
    }

    private static string LocalFile(DocumentStore store) => Path.Combine(store.DocsDir, LocalId, "page_001.jpg");

    private static DocRecord Doc(string id, string? folder = null, bool locked = false) => new()
    {
        Id = id, FolderId = folder, Title = "From backup", Locked = locked, Tags = ["restored"],
        Pages = [new DocPageRecord { FileName = "page_001.jpg", FilterMode = 2, Brightness = 4, Contrast = 5 }]
    };

    private static string Backup(string root, IEnumerable<DocRecord> docs, IEnumerable<FolderRecord>? folders = null, int version = 1) =>
        WritePayload(root, docs, folders, version);

    private static string WritePayload(string root, IEnumerable<DocRecord> docs, IEnumerable<FolderRecord>? folders = null, int version = 1)
    {
        var payload = new BackupPayload
        {
            Version = version, Settings = new AppSettings { UserName = "Source", MasterPin = "1111" },
            Index = new VaultIndex { Documents = docs.ToList(), Folders = folders?.ToList() ?? [] }
        };
        foreach (var doc in payload.Index.Documents)
            foreach (var page in doc.Pages)
                payload.PageFilesBase64[$"{doc.Id}/{page.FileName}"] = JpegBase64;
        return Write(root, payload);
    }

    private static string Write(string root, BackupPayload payload) => WriteText(root, JsonSerializer.Serialize(payload));

    private static string WriteText(string root, string text)
    {
        string path = Path.Combine(root, $"restore-backup-{++_serial}.json");
        File.WriteAllText(path, text);
        return path;
    }

    private static int FindSof(byte[] input)
    {
        for (int i = 2; i + 8 < input.Length; i++)
            if (input[i] == 0xff && input[i + 1] == 0xc0) return i + 1;
        throw new Exception("SOF marker absent in test fixture");
    }

    private static void RejectPreserves(DocumentStore store, string path, string reason) =>
        SnapshotPreserved(store, () => store.RestoreBackupCore(path, CheckFixtureDecoder), reason);

    private static void SnapshotPreserved(DocumentStore store, Action attempt, string reason)
    {
        var previousIndex = store.Index;
        byte[] oldIndex = File.ReadAllBytes(store.IndexPath);
        byte[] oldSettings = File.ReadAllBytes(store.SettingsPath);
        try { attempt(); throw new Exception("Restore should have failed: " + reason); }
        catch (Exception ex) when (ex is IOException or InvalidDataException) { }
        Need(ReferenceEquals(store.Index, previousIndex) && File.ReadAllBytes(store.IndexPath).SequenceEqual(oldIndex) &&
            File.ReadAllBytes(store.SettingsPath).SequenceEqual(oldSettings) && File.ReadAllBytes(LocalFile(store)).SequenceEqual(OriginalPage),
            "Failed restore changed existing data: " + reason);
    }

    private static void CheckFixtureDecoder(byte[] data, (int Width, int Height) measured)
    {
        Need(data.SequenceEqual(Jpeg) && measured == (17, 23), "Unexpected test JPEG or geometry reached decoder");
    }

    private static void Expect<T>(Action attempt, string reason) where T : Exception
    {
        try { attempt(); }
        catch (T) { return; }
        throw new InvalidOperationException("Expected failure: " + reason);
    }

    private static void Need(bool check, string reason)
    {
        if (!check) throw new InvalidOperationException(reason);
    }
}
