using System.Diagnostics;
using System.Drawing;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
using CamLabDesktop;

// The encoded-content fixture enters the same filesystem commit path as the application.
// On Windows, also exercise the application's actual bitmap encoder/validator (no GUI required).
if (args.Length == 4 && args[0] == "--restore-crash")
{
    RestoreTests.Crash(args[1], args[2], args[3]);
    return;
}

if (args.Length == 3 && args[0] == "--crash")
{
    var crashingStore = new DocumentStore(args[1]);
    VaultSaveCheckpoint target = Enum.Parse<VaultSaveCheckpoint>(args[2]);
    Save(crashingStore, "Replacement", "replacement-1", "replacement-2", (point, _) =>
    {
        if (point == target) Process.GetCurrentProcess().Kill();
    });
    throw new InvalidOperationException("The crash checkpoint was not reached.");
}

string root = Path.Combine(Path.GetTempPath(), $"camlab-vault-test-{Guid.NewGuid():N}");
try
{
    CheckInjectedFailure(root, "encoder failed after writing bytes", (store) =>
        Save(store, "Replacement", "one", "two", null, (i, stream) =>
        {
            stream.Write(new byte[] { 1, 2, 3 });
            if (i == 1) throw new IOException("injected encoder write failure");
        }, (_, _) => { }));
    CheckInjectedFailure(root, "re-read validation failed on page 2", (store) =>
        Save(store, "Replacement", "one", "two", null, validator: (i, _) =>
        {
            if (i == 1) throw new InvalidDataException("injected validation failure");
        }));
    CheckInjectedFailure(root, "failure after moving the first page", (store) =>
        Save(store, "Replacement", "one", "two", (point, page) =>
        {
            if (point == VaultSaveCheckpoint.PagePromoted && page == 0) throw new IOException("injected move failure");
        }));
    CheckInjectedFailure(root, "failure before replacing the validated index", (store) =>
        Save(store, "Replacement", "one", "two", (point, _) =>
        {
            if (point == VaultSaveCheckpoint.IndexValidated) throw new IOException("injected index replacement failure");
        }));

    var success = LegacyVault(root, "success");
    var original = success.Index.Documents.Single();
    var saved = Save(success, "Replacement", "replacement-1", "replacement-2");
    var reopened = new DocumentStore(success.RootDir);
    var current = reopened.Index.Documents.Single();
    Require(saved.Id == original.Id && current.Id == original.Id, "Existing document identity changed");
    Require(current.CreatedAt == original.CreatedAt && current.Locked && current.FolderId == "folder", "Existing compatibility fields changed");
    Require(current.Title == "Replacement" && current.Tags.SequenceEqual(new[] { "new tag" }), "New metadata not persisted");
    Require(current.Pages.Select(p => p.FilterMode).SequenceEqual(new[] { 1, 2 }), "Filter metadata lost");
    Require(current.Pages.Select(p => p.Brightness).SequenceEqual(new[] { 3, 4 }), "Brightness metadata lost");
    Require(current.Pages.Select(p => p.Contrast).SequenceEqual(new[] { 5, 6 }), "Contrast metadata lost");
    Require(ReadPages(reopened).SequenceEqual(new[] { "replacement-1", "replacement-2" }), "New pages do not match published index");
    Require(ReadLegacyPage(success) == "legacy", "Legacy page overwritten");
    Require(original.Title == "Legacy" && original.Pages.Single().FileName == "page_001.jpg", "Previous in-memory snapshot changed");

    var stale = new DocumentStore(success.RootDir);
    Save(success, "Fresh writer", "fresh-1", "fresh-2");
    ExpectFailure(() => Save(stale, "Stale writer", "stale-1", "stale-2"), "Stale writer should be rejected");
    Require(ReadPages(new DocumentStore(success.RootDir)).SequenceEqual(new[] { "fresh-1", "fresh-2" }), "Stale writer replaced newer pages");

    ExpectFailure(() => stale.DeletePermanently("legacydoc123"), "A stale permanent delete must fail before purging files");
    ExpectFailure(stale.EmptyTrash, "Stale empty-trash must fail before purging files");
    Require(ReadLegacyPage(success) == "legacy" &&
        ReadPages(new DocumentStore(success.RootDir)).SequenceEqual(new[] { "fresh-1", "fresh-2" }),
        "A stale deletion purged committed pages");

    var backupPath = Path.Combine(root, "existing.backup.json");
    var freshContext = new DocumentStore(success.RootDir);
    freshContext.ExportBackup(backupPath);
    // Backup parsing has its own test fixtures below; this stale fixture intentionally uses fake pages.
    ExpectFailure(() => stale.RestoreBackupCore(backupPath, (_, _) => { }), "A malformed backup must fail before writing pages");
    Require(ReadPages(new DocumentStore(success.RootDir)).SequenceEqual(new[] { "fresh-1", "fresh-2" }),
        "A stale restore replaced committed pages");

    var purge = LegacyVault(root, "purge");
    purge.MoveToTrash("legacydoc123");
    purge.EmptyTrash();
    Require(new DocumentStore(purge.RootDir).Index.Documents.Count == 0, "Empty trash did not update the durable index");
    Require(!Directory.Exists(Path.Combine(purge.DocsDir, "legacydoc123")), "Empty trash did not remove files after publish");

    var bad = LegacyVault(root, "malformed");
    File.WriteAllText(bad.IndexPath, "{data was damaged");
    byte[] damaged = File.ReadAllBytes(bad.IndexPath);
    ExpectFailure(() => Save(new DocumentStore(bad.RootDir), "Bad input", "one", "two"),
        "A damaged index should block rather than silently reinitialize");
    Require(File.ReadAllBytes(bad.IndexPath).SequenceEqual(damaged), "Damaged index was silently overwritten");
    Require(ReadLegacyPage(bad) == "legacy", "Malformed-index guard changed old pages");

    var fresh = new DocumentStore(Path.Combine(root, "fresh"));
    ExpectFailure(() => fresh.SaveEncodedDocument(null, "New", null, null, 1, [], [], [],
        (_, sink) => sink.Write(new byte[] { 1, 2 }), (_, _) => throw new IOException("injected")),
        "New-document failure should propagate");
    Require(!File.Exists(fresh.IndexPath) && fresh.Index.Documents.Count == 0, "Failed new save published a document");
    fresh.SaveEncodedDocument(null, "New", null, null, 1, [], [], [],
        (_, sink) => sink.Write(Encoding.UTF8.GetBytes("new page")), (_, _) => { });
    Require(ReadPages(new DocumentStore(fresh.RootDir)).SequenceEqual(new[] { "new page" }), "First index creation failed");

    foreach (var point in new[] { VaultSaveCheckpoint.PagePromoted, VaultSaveCheckpoint.IndexValidated, VaultSaveCheckpoint.IndexPublished })
    {
        var test = LegacyVault(root, point.ToString());
        byte[] initial = File.ReadAllBytes(test.IndexPath);
        RunCrashChild(test.RootDir, point);
        var restart = new DocumentStore(test.RootDir);
        if (point == VaultSaveCheckpoint.IndexPublished)
        {
            Require(ReadPages(restart).SequenceEqual(new[] { "replacement-1", "replacement-2" }), "Publish then crash left missing current pages");
            Require(restart.Index.Documents.Single().Id == "legacydoc123", "Crash changed document identity");
        }
        else
        {
            Require(File.ReadAllBytes(test.IndexPath).SequenceEqual(initial), "Pre-publish crash modified the legacy index");
            Require(ReadPages(restart).SequenceEqual(new[] { "legacy" }), "Pre-publish crash made legacy data inaccessible");
        }
        Require(ReadLegacyPage(test) == "legacy", "Abrupt stop deleted legacy data");
    }

    RestoreTests.Run(root);
    if (OperatingSystem.IsWindows()) RunRealBitmapSave(root);
    Console.WriteLine("PASS: Windows vault committed complete generations only. Legacy bytes/identity survive disk faults and abrupt termination.");
    if (!OperatingSystem.IsWindows()) Console.WriteLine("Skipped System.Drawing bitmap codec assertions: Windows is required.");
}
finally { Directory.Delete(root, recursive: true); }

static DocRecord Save(DocumentStore store, string title, string first, string second,
    Action<VaultSaveCheckpoint, int>? checkpoint = null, Action<int, Stream>? encoder = null,
    Action<int, Stream>? validator = null)
{
    string[] fixtures = [first, second];
    return store.SaveEncodedDocument("legacydoc123", title, "folder", ["new tag"], 2, [1, 2], [3, 4], [5, 6],
        encoder ?? ((i, stream) => stream.Write(Encoding.UTF8.GetBytes(fixtures[i]))),
        validator ?? ((i, stream) =>
        {
            using var r = new StreamReader(stream, leaveOpen: true);
            Require(r.ReadToEnd() == fixtures[i], "Freshly encoded page did not validate");
        }), checkpoint);
}

static void CheckInjectedFailure(string root, string name, Action<DocumentStore> attempt)
{
    var store = LegacyVault(root, Guid.NewGuid().ToString("N"));
    string docFolder = Path.Combine(store.DocsDir, "legacydoc123");
    byte[] before = File.ReadAllBytes(store.IndexPath);
    var prior = store.Index;
    ExpectFailure(() => attempt(store), name);
    Require(ReferenceEquals(store.Index, prior), name + ": changed in-memory index");
    Require(File.ReadAllBytes(store.IndexPath).SequenceEqual(before), name + ": changed old index bytes");
    Require(ReadPages(new DocumentStore(store.RootDir)).SequenceEqual(new[] { "legacy" }), name + ": changed old page bytes");
    Require(Directory.GetFiles(docFolder).Length == 1, name + ": left promoted/staging files after handled failure");
    Require(!Directory.EnumerateFiles(store.RootDir, "*.tmp").Any(), "A handled failure left a temporary index");
}

static DocumentStore LegacyVault(string root, string name)
{
    string path = Path.Combine(root, name);
    var store = new DocumentStore(path);
    const string id = "legacydoc123";
    var doc = new DocRecord
    {
        Id = id, FolderId = "folder", Title = "Legacy", CreatedAt = new DateTime(2021, 8, 10), Locked = true,
        Tags = ["original tag"], Pages = [new DocPageRecord { FileName = "page_001.jpg" }]
    };
    var legacyIndex = new VaultIndex
    {
        Folders = [new FolderRecord { Id = "folder", Name = "Folder" }],
        Documents = [doc]
    };
    File.WriteAllText(Path.Combine(store.GetDocDir(id), "page_001.jpg"), "legacy");
    // Include UTF-8 BOM as well as the legacy flat page filename/schema.
    File.WriteAllText(store.IndexPath, JsonSerializer.Serialize(legacyIndex), new UTF8Encoding(true));
    return new DocumentStore(path);
}

static string[] ReadPages(DocumentStore store)
{
    var doc = store.Index.Documents.Single();
    return doc.Pages.Select(p => File.ReadAllText(Path.Combine(store.DocsDir, doc.Id, p.FileName))).ToArray();
}

static string ReadLegacyPage(DocumentStore store) =>
    File.ReadAllText(Path.Combine(store.DocsDir, "legacydoc123", "page_001.jpg"));

static void RunCrashChild(string root, VaultSaveCheckpoint checkpoint)
{
    string entry = Environment.ProcessPath ?? throw new InvalidOperationException("Could not resolve test executable.");
    var start = new ProcessStartInfo(entry) { UseShellExecute = false };
    if (Path.GetFileNameWithoutExtension(entry).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
        start.ArgumentList.Add(System.Reflection.Assembly.GetExecutingAssembly().Location);
    start.ArgumentList.Add("--crash");
    start.ArgumentList.Add(root);
    start.ArgumentList.Add(checkpoint.ToString());
    using var child = Process.Start(start) ?? throw new InvalidOperationException("Cannot start crash-test child.");
    if (!child.WaitForExit(10_000))
    {
        child.Kill();
        child.WaitForExit();
        throw new TimeoutException("Crash-test child did not finish");
    }
    Require(child.ExitCode != 0, "The crash test unexpectedly returned successfully");
}

[SupportedOSPlatform("windows")]
static void RunRealBitmapSave(string root)
{
    var store = new DocumentStore(Path.Combine(root, "windows-bitmap"));
    using var initial = new Bitmap(73, 41);
    initial.SetPixel(1, 1, Color.Red);
    var doc = store.SaveDocument(null, "Original fixture", null, null, [initial], [0], [0], [0]);
    string oldImage = Path.Combine(store.DocsDir, doc.Id, doc.Pages[0].FileName);
    byte[] firstJpeg = File.ReadAllBytes(oldImage);
    byte[] firstIndex = File.ReadAllBytes(store.IndexPath);
    using var invalid = new Bitmap(32, 32);
    invalid.Dispose();
    try
    {
        store.SaveDocument(doc.Id, "Failed", null, null, [initial, invalid], [0, 0], [0, 0], [0, 0]);
        throw new Exception("Disposed bitmap did not fail");
    }
    catch (Exception ex) when (ex is ArgumentException or System.Runtime.InteropServices.ExternalException) { }
    Require(File.ReadAllBytes(store.IndexPath).SequenceEqual(firstIndex), "Failed real codec modified old index");
    Require(File.ReadAllBytes(oldImage).SequenceEqual(firstJpeg), "Failed real codec modified old JPEG");
    using var second = new Bitmap(19, 29);
    var next = store.SaveDocument(doc.Id, "New fixture", null, null, [second], [0], [0], [0]);
    Require(doc.Id == next.Id, "Windows bitmap save changed the document ID");
    using var actual = DocumentStore.LoadBitmapNoLock(Path.Combine(store.DocsDir, next.Id, next.Pages[0].FileName));
    Require(actual != null && actual.Width == 19 && actual.Height == 29, "New JPEG is not independently readable");
    Require(File.ReadAllBytes(oldImage).SequenceEqual(firstJpeg), "Windows bitmap save overwrote the previous JPEG");
}

static void ExpectFailure(Action attempt, string why)
{
    try { attempt(); }
    catch (Exception ex) when (ex is IOException or InvalidDataException) { return; }
    throw new InvalidOperationException("Expected failure: " + why);
}

static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

namespace CamLabDesktop
{
    // Image filters are not part of these storage tests; never called.
    internal static class NativeEngine
    {
        internal static Bitmap ApplyDocFilterWithAdjust(Bitmap src, int filter, int brightness, int contrast)
            => throw new NotSupportedException("Thumbnail processing is outside the vault smoke test.");
    }
}
