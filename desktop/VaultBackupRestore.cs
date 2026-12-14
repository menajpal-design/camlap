using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.Versioning;
using System.Text.Json;

namespace CamLabDesktop;

public readonly record struct VaultRestoreResult(int ImportedDocuments, int SkippedExistingDocuments,
    int RemappedDocumentIds, int ImportedFolders, int SkippedExistingFolders);

internal enum VaultRestoreCheckpoint
{
    BeforePageWrite, AfterPageValidated, AfterDirectoryPromoted, BeforeIndexPublish, AfterIndexPublished
}

public sealed partial class DocumentStore
{
    internal const int RestoreMaxArchiveBytes = 128 * 1024 * 1024;
    internal const int RestoreMaxPageBytes = 16 * 1024 * 1024;
    private const int RestoreMaxContentBytes = 96 * 1024 * 1024;
    private const int RestoreMaxDocuments = 2000;
    private const int RestoreMaxFolders = 2000;
    private const int RestoreMaxPagesPerDocument = 500;
    private const int RestoreMaxPages = 8000;
    private const int RestoreMaxTokens = 400_000;
    private const long RestoreMaxPixels = 64_000_000;
    private static readonly StringComparer VaultNameComparer = StringComparer.OrdinalIgnoreCase;

    [SupportedOSPlatform("windows")]
    public VaultRestoreResult RestoreBackup(string backupPath) =>
        RestoreBackupCore(backupPath, ValidateWindowsJpeg);

    // Host tests inject only the optional native bitmap decoder and faults, not storage or parsing.
    internal VaultRestoreResult RestoreBackupCore(
        string backupPath, Action<byte[], (int Width, int Height)> decodeImage,
        Action<VaultRestoreCheckpoint, int>? checkpoint = null)
    {
        BackupPayload backup = ReadBoundedBackup(backupPath);
        ValidateBackupContents(backup, decodeImage);
        EnsureRealDirectory(RootDir);
        EnsureRealDirectory(DocsDir);

        using var writeLock = AcquireIndexWriteLock();
        EnsureIndexUnchanged();

        var localIds = new HashSet<string>(Index.Documents.Select(d => d.Id), VaultNameComparer);
        var existingOnDisk = new HashSet<string>(
            Directory.EnumerateFileSystemEntries(DocsDir).Select(path => Path.GetFileName(path)), VaultNameComparer);
        // Reserve all incoming IDs before generating alternates so we cannot steal an ID
        // from a later document in this same backup.
        var reserved = new HashSet<string>(localIds, VaultNameComparer);
        reserved.UnionWith(existingOnDisk);
        reserved.UnionWith(backup.Index.Documents.Select(d => d.Id));

        var candidate = new VaultIndex
        {
            Folders = new List<FolderRecord>(Index.Folders),
            Documents = new List<DocRecord>(Index.Documents)
        };
        var folderBindings = new Dictionary<string, string>(VaultNameComparer);
        int importedFolders = 0, skippedFolders = 0;
        foreach (var folder in backup.Index.Folders)
        {
            var existing = candidate.Folders.FirstOrDefault(f => VaultNameComparer.Equals(f.Id, folder.Id));
            if (existing == null)
            {
                candidate.Folders.Add(folder);
                folderBindings.Add(folder.Id, folder.Id);
                importedFolders++;
            }
            else
            {
                folderBindings.Add(folder.Id, existing.Id);
                skippedFolders++;
            }
        }

        var additions = new List<(string SourceId, DocRecord Doc)>();
        int skippedDocs = 0, remappedDocs = 0;
        bool needsLocalPin = false;
        foreach (var doc in backup.Index.Documents)
        {
            if (localIds.Contains(doc.Id))
            {
                skippedDocs++;
                continue;
            }

            needsLocalPin |= doc.Locked;

            string oldId = doc.Id;
            if (existingOnDisk.Contains(oldId))
            {
                // An unindexed directory may be recoverable after another interruption. Never touch it.
                string newId;
                do { newId = Guid.NewGuid().ToString("N")[..12]; } while (!reserved.Add(newId));
                doc.Id = newId;
                remappedDocs++;
            }

            if (doc.FolderId != null)
                doc.FolderId = folderBindings[doc.FolderId];

            additions.Add((oldId, doc));
            candidate.Documents.Add(doc);
        }

        if (needsLocalPin) EnsureExistingLocalPin();

        var summary = new VaultRestoreResult(additions.Count, skippedDocs, remappedDocs, importedFolders, skippedFolders);
        if (additions.Count == 0 && importedFolders == 0)
            return summary;

        string stagingRoot = Path.Combine(DocsDir, $".camlab-restore-{Guid.NewGuid():N}.tmp");
        var stagedDirs = new List<string>();
        var stagedPages = new List<string>();
        var promotedPages = new List<(string Path, int Size)>();
        bool ownsStagingRoot = false;
        try
        {
            if (additions.Count > 0)
            {
                // This name is generated, not backup-supplied, and the entire operation holds the vault lock.
                if (EntryExists(stagingRoot)) throw new IOException("ব্যাকআপের অস্থায়ী ফোল্ডার তৈরি করা যায়নি।");
                Directory.CreateDirectory(stagingRoot);
                ownsStagingRoot = true;
                int written = 0;
                foreach (var (sourceId, doc) in additions)
                {
                    string stageDoc = ChildPath(stagingRoot, doc.Id);
                    Directory.CreateDirectory(stageDoc);
                    stagedDirs.Add(stageDoc);
                    foreach (var page in doc.Pages)
                    {
                        string stagedPage = ChildPath(stageDoc, page.FileName);
                        byte[] decoded = DecodeBackupPage(backup.PageFilesBase64[$"{sourceId}/{page.FileName}"]);
                        checkpoint?.Invoke(VaultRestoreCheckpoint.BeforePageWrite, written);
                        using (var output = new FileStream(stagedPage, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                        {
                            stagedPages.Add(stagedPage);
                            output.Write(decoded);
                            output.Flush(flushToDisk: true);
                        }
                        byte[] persisted = File.ReadAllBytes(stagedPage);
                        if (!persisted.AsSpan().SequenceEqual(decoded))
                            throw new IOException("লেখার পর ব্যাকআপের একটি পেজ যাচাই করা যায়নি।");
                        checkpoint?.Invoke(VaultRestoreCheckpoint.AfterPageValidated, written++);
                    }
                }

                int promotedCount = 0;
                foreach (var (_, doc) in additions)
                {
                    string to = ChildPath(DocsDir, doc.Id);
                    // Directory.Move is same-volume and never replaces a preexisting file/directory.
                    Directory.Move(ChildPath(stagingRoot, doc.Id), to);
                    foreach (var page in doc.Pages)
                    {
                        string path = ChildPath(to, page.FileName);
                        var info = new FileInfo(path);
                        if (!info.Exists || info.Length is <= 0 or > RestoreMaxPageBytes)
                            throw new IOException("ব্যাকআপের প্রকাশের জন্য প্রস্তুত একটি পেজ পাওয়া যায়নি।");
                        promotedPages.Add((path, (int)info.Length));
                    }
                    checkpoint?.Invoke(VaultRestoreCheckpoint.AfterDirectoryPromoted, promotedCount++);
                }
            }

            PublishIndex(candidate, () =>
            {
                checkpoint?.Invoke(VaultRestoreCheckpoint.BeforeIndexPublish, -1);
                if (needsLocalPin) EnsureExistingLocalPin();
                foreach (var (path, size) in promotedPages)
                {
                    var info = new FileInfo(path);
                    if (!info.Exists || info.Length != size)
                        throw new IOException("ব্যাকআপের পেজ ইন্ডেক্স প্রকাশের আগে বদলে গেছে।");
                }
            });
            Index = candidate;
            checkpoint?.Invoke(VaultRestoreCheckpoint.AfterIndexPublished, -1);
            return summary;
        }
        finally
        {
            // Only remove individual staged files and empty staging directories we created.
            // Never attempt to roll back promoted directories on a guessed publish outcome.
            foreach (string page in stagedPages) TryDelete(page);
            foreach (string dir in stagedDirs) TryDeleteEmptyDirectory(dir);
            if (ownsStagingRoot) TryDeleteEmptyDirectory(stagingRoot);
        }
    }

    private void EnsureExistingLocalPin()
    {
        try
        {
            using var settingsFile = new FileStream(SettingsPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (settingsFile.Length <= 1_048_576)
            {
                var durableSettings = JsonSerializer.Deserialize<AppSettings>(settingsFile, JsonOpts);
                if (!string.IsNullOrWhiteSpace(durableSettings?.MasterPin)) return;
            }
        }
        catch (FileNotFoundException) { }
        catch (JsonException) { }
        throw RestoreInvalid("ব্যাকআপে লক করা ডকুমেন্ট আছে। আগে এই ডিভাইসে মাস্টার পিন সেট করুন।");
    }

    private static BackupPayload ReadBoundedBackup(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (file.Length is <= 0 or > RestoreMaxArchiveBytes)
            throw RestoreInvalid("ব্যাকআপ ফাইল খালি বা ১২৮ MiB-এর বেশি।");

        byte[] bytes = new byte[(int)file.Length];
        file.ReadExactly(bytes);
        if (file.ReadByte() != -1)
            throw RestoreInvalid("পড়ার সময় ব্যাকআপ ফাইলের আকার বদলে গেছে।");
        ReadOnlySpan<byte> json = bytes;
        if (json.StartsWith(new byte[] { 0xEF, 0xBB, 0xBF })) json = json[3..];

        try
        {
            ValidateJsonEnvelope(json);
            var backup = JsonSerializer.Deserialize<BackupPayload>(json, JsonOpts)
                ?? throw RestoreInvalid("ব্যাকআপ ফাইলটি সঠিক নয়।");
            if (backup.Version != 1 || backup.Index?.Documents == null || backup.Index.Folders == null || backup.PageFilesBase64 == null)
                throw RestoreInvalid("অসমর্থিত বা অসম্পূর্ণ ব্যাকআপ ফরম্যাট।");
            return backup;
        }
        catch (JsonException ex) { throw new InvalidDataException("ব্যাকআপের JSON পড়া যায়নি।", ex); }
    }

    private static void ValidateJsonEnvelope(ReadOnlySpan<byte> json)
    {
        var reader = new Utf8JsonReader(json, new JsonReaderOptions { MaxDepth = 24 });
        if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
            throw RestoreInvalid("ব্যাকআপের মূল অংশ সঠিক নয়।");
        var propertyStack = new Stack<HashSet<string>?>();
        var rootKeys = new HashSet<string>(VaultNameComparer);
        propertyStack.Push(rootKeys);
        int tokens = 1;
        while (reader.Read())
        {
            if (++tokens > RestoreMaxTokens) throw RestoreInvalid("ব্যাকআপে অনুমোদিত সংখ্যার বেশি রেকর্ড আছে।");
            switch (reader.TokenType)
            {
                case JsonTokenType.StartObject:
                    propertyStack.Push(new HashSet<string>(VaultNameComparer));
                    break;
                case JsonTokenType.StartArray:
                    propertyStack.Push(null);
                    break;
                case JsonTokenType.EndObject:
                case JsonTokenType.EndArray:
                    propertyStack.Pop();
                    break;
                case JsonTokenType.PropertyName:
                    if (reader.ValueSpan.Length > 300 ||
                        !propertyStack.Peek()!.Add(reader.GetString()!))
                        throw RestoreInvalid("ব্যাকআপে পুনরাবৃত্ত বা অস্বাভাবিক কী আছে।");
                    break;
                case JsonTokenType.String:
                    // Largest legitimate token is one Base64 page; the archive has a separate total size limit.
                    if (reader.ValueSpan.Length > (RestoreMaxPageBytes + 2) / 3 * 4 + 4)
                        throw RestoreInvalid("ব্যাকআপের একটি অংশ অনুমোদিত সীমার চেয়ে বড়।");
                    break;
            }
        }

        if (!rootKeys.Contains("Version") || !rootKeys.Contains("Index") || !rootKeys.Contains("PageFilesBase64"))
            throw RestoreInvalid("ব্যাকআপে প্রয়োজনীয় তথ্য নেই।");
    }

    private static void ValidateBackupContents(BackupPayload backup, Action<byte[], (int Width, int Height)> decodeImage)
    {
        if (backup.Index.Documents.Count > RestoreMaxDocuments || backup.Index.Folders.Count > RestoreMaxFolders ||
            backup.PageFilesBase64.Count > RestoreMaxPages)
            throw RestoreInvalid("ব্যাকআপে অনুমোদিত সংখ্যার বেশি ডকুমেন্ট, ফোল্ডার বা পেজ আছে।");

        var folderIds = new HashSet<string>(VaultNameComparer);
        foreach (var folder in backup.Index.Folders)
        {
            if (folder == null || !IsPortableSegment(folder.Id, 80, allowDot: false) ||
                !folderIds.Add(folder.Id) || !IsBoundedLabel(folder.Name, 256))
                throw RestoreInvalid("ব্যাকআপে ফোল্ডারের নাম বা পরিচয় সঠিক নয়।");
        }

        var docIds = new HashSet<string>(VaultNameComparer);
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var doc in backup.Index.Documents)
        {
            if (doc == null || !IsPortableSegment(doc.Id, 80, allowDot: false) || !docIds.Add(doc.Id) ||
                !IsBoundedLabel(doc.Title, 512) ||
                (doc.FolderId != null && !folderIds.Contains(doc.FolderId)) ||
                doc.Tags == null || doc.Tags.Count > 64 || doc.Tags.Any(tag => !IsBoundedLabel(tag, 128)) ||
                doc.Pages == null || doc.Pages.Count is <= 0 or > RestoreMaxPagesPerDocument)
                throw RestoreInvalid("ব্যাকআপে ডকুমেন্টের তথ্য সঠিক নয়।");

            var pageNames = new HashSet<string>(VaultNameComparer);
            foreach (var page in doc.Pages)
            {
                if (page == null || !IsPortableSegment(page.FileName, 128, allowDot: true) ||
                    !(page.FileName.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) ||
                        page.FileName.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase)) ||
                    !pageNames.Add(page.FileName))
                    throw RestoreInvalid("ব্যাকআপে পেজের নাম সঠিক নয় বা একই পেজ দুবার আছে।");

                if (!keys.Add($"{doc.Id}/{page.FileName}") || keys.Count > RestoreMaxPages)
                    throw RestoreInvalid("ব্যাকআপে অনুমোদিত সংখ্যার বেশি পেজ আছে।");
            }
        }

        // Every key must be an exact validated document/page pair, including keys for skipped documents.
        // Extra files, missing files, case aliases and paths with extra components are all rejected.
        if (backup.PageFilesBase64.Count != keys.Count || !backup.PageFilesBase64.Keys.All(keys.Contains))
            throw RestoreInvalid("ব্যাকআপের পেজগুলোর তালিকা ফাইলের সঙ্গে মেলেনি।");

        long decodedBytes = 0;
        foreach (string base64 in backup.PageFilesBase64.Values)
        {
            byte[] bytes = DecodeBackupPage(base64);
            decodedBytes += bytes.Length;
            if (decodedBytes > RestoreMaxContentBytes)
                throw RestoreInvalid("ব্যাকআপের পেজগুলোর মোট আকার ৯৬ MiB-এর বেশি।");
            var geometry = ReadJpegGeometry(bytes); // Bound dimensions before invoking native decoding.
            decodeImage(bytes, geometry);
        }
    }

    private static byte[] DecodeBackupPage(string? base64)
    {
        if (string.IsNullOrEmpty(base64) || base64.Length > (RestoreMaxPageBytes + 2) / 3 * 4)
            throw RestoreInvalid("ব্যাকআপে একটি পেজ খালি বা ১৬ MiB-এর বেশি।");
        try
        {
            byte[] bytes = Convert.FromBase64String(base64);
            if (bytes.Length is <= 0 or > RestoreMaxPageBytes)
                throw RestoreInvalid("ব্যাকআপে একটি পেজ খালি বা ১৬ MiB-এর বেশি।");
            return bytes;
        }
        catch (FormatException ex) { throw new InvalidDataException("ব্যাকআপের একটি পেজের ডেটা সঠিক নয়।", ex); }
    }

    private static (int Width, int Height) ReadJpegGeometry(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 12 || bytes[0] != 0xff || bytes[1] != 0xd8 || bytes[^2] != 0xff || bytes[^1] != 0xd9)
            throw RestoreInvalid("ব্যাকআপের একটি পেজ সম্পূর্ণ JPEG নয়।");
        for (int pos = 2; pos < bytes.Length - 4;)
        {
            if (bytes[pos++] != 0xff) break;
            while (pos < bytes.Length && bytes[pos] == 0xff) pos++;
            if (pos + 2 >= bytes.Length) break;
            byte marker = bytes[pos++];
            if (marker is 0xd9 or 0xda or 0x00) break;
            if (marker is 0x01 or >= 0xd0 and <= 0xd7) continue;
            int length = bytes[pos] * 256 + bytes[pos + 1];
            if (length < 2 || length > bytes.Length - pos) break;
            if (marker is >= 0xc0 and <= 0xcf && marker is not (0xc4 or 0xc8 or 0xcc) && length >= 8)
            {
                int height = bytes[pos + 3] * 256 + bytes[pos + 4];
                int width = bytes[pos + 5] * 256 + bytes[pos + 6];
                if (width is <= 0 or > 12_000 || height is <= 0 or > 12_000 || (long)width * height > RestoreMaxPixels)
                    throw RestoreInvalid("ব্যাকআপের একটি JPEG পেজের মাপ অনুমোদিত সীমার বাইরে।");
                return (width, height);
            }
            pos += length;
        }

        throw RestoreInvalid("ব্যাকআপের একটি JPEG পেজের মাপ পড়া যায়নি।");
    }

    [SupportedOSPlatform("windows")]
    private static void ValidateWindowsJpeg(byte[] bytes, (int Width, int Height) size)
    {
        try
        {
            using var source = new MemoryStream(bytes, writable: false);
            using var image = Image.FromStream(source, useEmbeddedColorManagement: false, validateImageData: true);
            if (image.RawFormat.Guid != ImageFormat.Jpeg.Guid || image.Width != size.Width || image.Height != size.Height)
                throw RestoreInvalid("ব্যাকআপের একটি পেজ JPEG হিসেবে যাচাই করা যায়নি।");
        }
        catch (Exception ex) when (ex is ArgumentException or System.Runtime.InteropServices.ExternalException)
        {
            throw new InvalidDataException("ব্যাকআপের একটি JPEG পেজ পড়া যায়নি।", ex);
        }
    }

    private static bool IsBoundedLabel(string? text, int limit) =>
        text != null && text.Length <= limit && !string.IsNullOrWhiteSpace(text) && !text.Any(char.IsControl);

    private static bool IsPortableSegment(string? name, int maxLength, bool allowDot)
    {
        if (string.IsNullOrEmpty(name) || name.Length > maxLength || !char.IsAsciiLetterOrDigit(name[0]) || name.EndsWith('.'))
            return false;
        foreach (char c in name)
            if (!char.IsAsciiLetterOrDigit(c) && c is not ('_' or '-') && !(allowDot && c == '.'))
                return false;
        string stem = name.Split('.', 2)[0].ToUpperInvariant();
        return stem is not ("CON" or "PRN" or "AUX" or "NUL") &&
            !(stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) || stem.StartsWith("LPT", StringComparison.Ordinal))
                && char.IsAsciiDigit(stem[3]));
    }

    private static string ChildPath(string parent, string name)
    {
        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(parent));
        string full = Path.GetFullPath(Path.Combine(root, name));
        if (!VaultNameComparer.Equals(Path.GetDirectoryName(full), root) || !StringComparer.Ordinal.Equals(Path.GetFileName(full), name))
            throw RestoreInvalid("ব্যাকআপে ভল্টের বাইরে ফাইলের অবস্থান বাতিল করা হয়েছে।");
        return full;
    }

    private static void EnsureRealDirectory(string path)
    {
        FileAttributes attrs = File.GetAttributes(path);
        if ((attrs & FileAttributes.Directory) == 0 || (attrs & FileAttributes.ReparsePoint) != 0)
            throw new IOException("ভল্টের আসল ফোল্ডারটি ব্যবহার করুন; লিঙ্কে ব্যাকআপ রিস্টোর করা যায় না।");
    }

    private static bool EntryExists(string path)
    {
        try { _ = File.GetAttributes(path); return true; }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
    }

    private static void TryDeleteEmptyDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0)
                Directory.Delete(path, recursive: false);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static InvalidDataException RestoreInvalid(string message) => new(message);
}
