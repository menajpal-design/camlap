using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Security.Cryptography;
using System.Runtime.Versioning;

namespace CamLabDesktop;

public sealed class DocPageRecord
{
    public string FileName { get; set; } = "";
    public int FilterMode { get; set; } = 2; // 2 = Magic Color
    public int Brightness { get; set; } = 0;
    public int Contrast { get; set; } = 0;
}

public sealed class DocRecord
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];
    public string Title { get; set; } = "নতুন ডকুমেন্ট";
    public string? FolderId { get; set; }
    public List<string> Tags { get; set; } = new();
    public List<DocPageRecord> Pages { get; set; } = new();
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public DateTime UpdatedAt { get; set; } = DateTime.Now;
    public bool IsTrashed { get; set; }
    public DateTime? TrashedAt { get; set; }
    public bool Locked { get; set; }
}

public sealed class FolderRecord
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];
    public string Name { get; set; } = "নতুন ফোল্ডার";
    public DateTime CreatedAt { get; set; } = DateTime.Now;
}

public sealed class AppSettings
{
    public string UserName { get; set; } = "camlab ব্যবহারকারী";
    public int DefaultFilter { get; set; } = 2; // Magic Color
    public bool AutoCrop { get; set; } = true;
    public bool AutoCapture { get; set; } = true;
    public string PdfPageSize { get; set; } = "A4"; // A4, Letter, Auto
    public int PdfQuality { get; set; } = 85;
    public bool DarkMode { get; set; } = false;
    public string MasterPin { get; set; } = "";
    public string DocNamePrefix { get; set; } = "camlab_";
}

public sealed class VaultIndex
{
    public List<FolderRecord> Folders { get; set; } = new();
    public List<DocRecord> Documents { get; set; } = new();
}

internal sealed class BackupPayload
{
    public int Version { get; set; } = 1;
    public DateTime ExportedAt { get; set; } = DateTime.Now;
    public AppSettings Settings { get; set; } = new();
    public VaultIndex Index { get; set; } = new();
    public Dictionary<string, string> PageFilesBase64 { get; set; } = new();
}

public sealed class DocumentStore
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public string RootDir { get; }
    public string DocsDir { get; }
    public string IndexPath { get; }
    public string SettingsPath { get; }

    public VaultIndex Index { get; private set; } = new();
    public AppSettings Settings { get; private set; } = new();
    private byte[]? _loadedIndexDigest;
    private bool _loadedIndexValid;

    public static readonly string[] BuiltInTags =
    {
        "আইডি কার্ড",
        "আইডি ফটো",
        "বই",
        "রসিদ",
        "অফিশিয়াল"
    };

    public DocumentStore() : this(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        "Downloads", "camlab", "vault"))
    {
    }

    internal DocumentStore(string rootDir)
    {
        RootDir = Path.GetFullPath(rootDir);
        DocsDir = Path.Combine(RootDir, "docs");
        IndexPath = Path.Combine(RootDir, "camlab_docs.json");
        SettingsPath = Path.Combine(RootDir, "camlab_settings.json");

        Directory.CreateDirectory(RootDir);
        Directory.CreateDirectory(DocsDir);

        Load();
    }

    public void Load()
    {
        _loadedIndexValid = false;
        try
        {
            byte[]? bytes = ReadExistingIndex();
            Index = bytes == null ? new VaultIndex() : DeserializeIndex(bytes);
            _loadedIndexDigest = bytes == null ? null : SHA256.HashData(bytes);
            _loadedIndexValid = true;
        }
        catch
        {
            // Keep the previous UX for a damaged index, but block writes to it.
            Index = new VaultIndex();
            _loadedIndexDigest = null;
        }

        try
        {
            if (File.Exists(SettingsPath))
            {
                string json = File.ReadAllText(SettingsPath);
                Settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOpts) ?? new AppSettings();
            }
        }
        catch
        {
            Settings = new AppSettings();
        }

        if (string.IsNullOrWhiteSpace(Settings.DocNamePrefix))
            Settings.DocNamePrefix = "camlab_";
        Settings.MasterPin ??= "";
    }

    public string BuildDefaultDocTitle(string? suffix = null)
    {
        string prefix = string.IsNullOrWhiteSpace(Settings.DocNamePrefix) ? "camlab_" : Settings.DocNamePrefix.Trim();
        if (!string.IsNullOrWhiteSpace(suffix))
            return $"{prefix}{suffix}_{DateTime.Now:yyyyMMdd_HHmm}";
        return $"{prefix}{DateTime.Now:yyyyMMdd_HHmm}";
    }

    public void SaveIndex()
    {
        using var writeLock = AcquireIndexWriteLock();
        EnsureIndexUnchanged();
        PublishIndex(Index, beforeReplace: null);
    }

    private FileStream AcquireIndexWriteLock()
    {
        return new FileStream(Path.Combine(RootDir, ".camlab-index-write.lock"),
            FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }

    private byte[]? ReadExistingIndex()
    {
        try { return File.ReadAllBytes(IndexPath); }
        catch (FileNotFoundException) { return null; }
    }

    private static VaultIndex DeserializeIndex(byte[] bytes)
    {
        ReadOnlySpan<byte> json = bytes;
        if (json.StartsWith(new byte[] { 0xEF, 0xBB, 0xBF })) json = json[3..];
        var result = JsonSerializer.Deserialize<VaultIndex>(json, JsonOpts);
        if (result == null || result.Documents == null || result.Folders == null ||
            result.Documents.Any(doc => doc?.Pages == null) ||
            result.Documents.Select(doc => doc.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() != result.Documents.Count)
            throw new InvalidDataException("ডকুমেন্ট তালিকা সঠিক নয়।");
        return result;
    }

    private void EnsureIndexUnchanged()
    {
        if (!_loadedIndexValid)
            throw new InvalidDataException("ডকুমেন্ট তালিকা পড়া যায়নি। পুরনো ফাইলের ওপর নতুন কিছু লেখা হয়নি।");
        byte[]? bytes = ReadExistingIndex();
        byte[]? digest = bytes == null ? null : SHA256.HashData(bytes);
        if ((_loadedIndexDigest == null) != (digest == null) ||
            (digest != null && !_loadedIndexDigest!.AsSpan().SequenceEqual(digest)))
            throw new IOException("অন্য উইন্ডোতে ডকুমেন্ট তালিকা বদলেছে। Cam Lab আবার খুলে চেষ্টা করুন।");
    }

    private void PublishIndex(VaultIndex candidate, Action? beforeReplace)
    {
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(candidate, JsonOpts);
        string stagedIndex = Path.Combine(RootDir, $".camlab-index-{Guid.NewGuid():N}.tmp");
        bool ownsStagedIndex = false;
        try
        {
            using (var stream = new FileStream(stagedIndex, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                ownsStagedIndex = true;
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }
            byte[] persisted = File.ReadAllBytes(stagedIndex);
            if (!bytes.AsSpan().SequenceEqual(persisted))
                throw new InvalidDataException("সংরক্ষণের আগে ডকুমেন্ট তালিকা যাচাই করা যায়নি।");
            _ = DeserializeIndex(persisted);
            byte[] digest = SHA256.HashData(persisted);
            beforeReplace?.Invoke();
            // Same-directory replacement publishes the complete JSON, never a truncated index.
            File.Move(stagedIndex, IndexPath, overwrite: true);
            _loadedIndexDigest = digest;
        }
        finally { if (ownsStagedIndex) TryDelete(stagedIndex); }
    }

    private static bool IsSafeDocId(string? id) => !string.IsNullOrWhiteSpace(id) &&
        id is not ("." or "..") && !id.EndsWith(' ') && !id.EndsWith('.') &&
        id.IndexOfAny(new[] { '/', '\\', ':' }) < 0 && id.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    public void SaveSettings()
    {
        Directory.CreateDirectory(RootDir);
        string json = JsonSerializer.Serialize(Settings, JsonOpts);
        File.WriteAllText(SettingsPath, json);
    }

    public string GetDocDir(string docId)
    {
        string dir = Path.Combine(DocsDir, docId);
        Directory.CreateDirectory(dir);
        return dir;
    }

    [SupportedOSPlatform("windows")]
    public DocRecord SaveDocument(
        string? existingDocId,
        string title,
        string? folderId,
        List<string>? tags,
        IReadOnlyList<Bitmap> rawPages,
        IReadOnlyList<int> filterModes,
        IReadOnlyList<int> brightnessList,
        IReadOnlyList<int> contrastList)
    {
        ImageCodecInfo jpgCodec = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
        using var encParams = new EncoderParameters(1);
        encParams.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 90L);
        return SaveEncodedDocument(existingDocId, title, folderId, tags, rawPages.Count,
            filterModes, brightnessList, contrastList,
            (i, sink) => rawPages[i].Save(sink, jpgCodec, encParams),
            (i, source) =>
            {
                using var image = Image.FromStream(source, useEmbeddedColorManagement: false, validateImageData: true);
                if (image.RawFormat.Guid != ImageFormat.Jpeg.Guid ||
                    image.Width != rawPages[i].Width || image.Height != rawPages[i].Height)
                    throw new InvalidDataException("সংরক্ষিত পেজের JPEG বা মাপ সঠিক নয়।");
            });
    }

    // Host tests inject only the image encoder/decoder; all file and index operations are production code.
    internal DocRecord SaveEncodedDocument(
        string? existingDocId, string title, string? folderId, List<string>? tags, int pageCount,
        IReadOnlyList<int> filterModes, IReadOnlyList<int> brightnessList, IReadOnlyList<int> contrastList,
        Action<int, Stream> encode, Action<int, Stream> validate,
        Action<VaultSaveCheckpoint, int>? checkpoint = null)
    {
        if (pageCount <= 0) throw new ArgumentException("সংরক্ষণ করার মতো কোনো পেজ নেই।", nameof(pageCount));
        using var writeLock = AcquireIndexWriteLock();
        EnsureIndexUnchanged();

        var current = string.IsNullOrWhiteSpace(existingDocId)
            ? null : Index.Documents.FirstOrDefault(d => d.Id == existingDocId);
        if (!string.IsNullOrWhiteSpace(existingDocId) && current == null)
            throw new IOException("এই ডকুমেন্ট আর খুঁজে পাওয়া যাচ্ছে না।");
        var doc = new DocRecord
        {
            Id = current?.Id ?? Guid.NewGuid().ToString("N")[..12],
            Title = string.IsNullOrWhiteSpace(title) ? BuildDefaultDocTitle() : title.Trim(),
            FolderId = folderId,
            Tags = tags != null ? new List<string>(tags) : new List<string>(),
            CreatedAt = current?.CreatedAt ?? DateTime.Now,
            UpdatedAt = DateTime.Now,
            Locked = current?.Locked ?? false
        };
        if (!IsSafeDocId(doc.Id))
            throw new InvalidDataException("ডকুমেন্টের পরিচয় সঠিক নয়।");
        string docDir = GetDocDir(doc.Id);
        string generation = Guid.NewGuid().ToString("N");
        var staged = new List<string>();
        var promoted = new List<string>();
        bool replacingIndex = false;
        try
        {
            for (int i = 0; i < pageCount; i++)
            {
                string fileName = $"render_{generation}_{i + 1:00000}.jpg";
                string finalPath = Path.Combine(docDir, fileName);
                string stagePath = finalPath + ".tmp";
                using (var sink = new FileStream(stagePath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
                {
                    staged.Add(stagePath);
                    encode(i, sink);
                    sink.Flush(flushToDisk: true);
                    if (sink.Length == 0) throw new InvalidDataException("একটি পেজ খালি অবস্থায় তৈরি হয়েছে।");
                    sink.Position = 0;
                    validate(i, sink);
                }
                checkpoint?.Invoke(VaultSaveCheckpoint.PageValidated, i);
                File.Move(stagePath, finalPath, overwrite: false);
                promoted.Add(finalPath);
                checkpoint?.Invoke(VaultSaveCheckpoint.PagePromoted, i);
                doc.Pages.Add(new DocPageRecord
                {
                    FileName = fileName,
                    FilterMode = i < filterModes.Count ? filterModes[i] : Settings.DefaultFilter,
                    Brightness = i < brightnessList.Count ? brightnessList[i] : 0,
                    Contrast = i < contrastList.Count ? contrastList[i] : 0
                });
            }

            var candidate = new VaultIndex
            {
                Folders = Index.Folders,
                Documents = new List<DocRecord>(Index.Documents)
            };
            if (current == null) candidate.Documents.Insert(0, doc);
            else candidate.Documents[candidate.Documents.IndexOf(current)] = doc;

            PublishIndex(candidate, () =>
            {
                checkpoint?.Invoke(VaultSaveCheckpoint.IndexValidated, -1);
                if (doc.Pages.Count != pageCount || promoted.Any(path => !File.Exists(path) || new FileInfo(path).Length == 0))
                    throw new InvalidDataException("নতুন ডকুমেন্ট পেজগুলো সম্পূর্ণ নয়।");
                replacingIndex = true;
            });
            Index = candidate;
            checkpoint?.Invoke(VaultSaveCheckpoint.IndexPublished, -1);
            // Do not delete old generations here: readers of the old index still need their files,
            // and retaining them is safer until a separately tested retention/recovery policy exists.
            return doc;
        }
        finally
        {
            foreach (string path in staged) TryDelete(path);
            // If a replacement throws after starting, do not guess whether the new index became visible.
            if (!replacingIndex)
                foreach (string path in promoted) TryDelete(path);
        }
    }

    [SupportedOSPlatform("windows")]
    public List<Bitmap> LoadDocumentRawPages(DocRecord doc)
    {
        var list = new List<Bitmap>();
        string docDir = Path.Combine(DocsDir, doc.Id);
        foreach (var p in doc.Pages)
        {
            string path = Path.Combine(docDir, p.FileName);
            if (!File.Exists(path)) continue;
            var bmp = LoadBitmapNoLock(path);
            if (bmp != null) list.Add(bmp);
        }
        return list;
    }

    [SupportedOSPlatform("windows")]
    public Bitmap? LoadDocumentThumbnail(DocRecord doc, int thumbW = 140, int thumbH = 180)
    {
        if (doc.Pages.Count == 0) return null;
        string path = Path.Combine(DocsDir, doc.Id, doc.Pages[0].FileName);
        if (!File.Exists(path)) return null;

        using var raw = LoadBitmapNoLock(path);
        if (raw == null) return null;

        var firstPage = doc.Pages[0];
        using var filtered = NativeEngine.ApplyDocFilterWithAdjust(raw, firstPage.FilterMode, firstPage.Brightness, firstPage.Contrast);

        var thumb = new Bitmap(thumbW, thumbH, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(thumb);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.FromArgb(241, 245, 249));

        float scale = Math.Min((float)(thumbW - 8) / filtered.Width, (float)(thumbH - 8) / filtered.Height);
        float dw = filtered.Width * scale;
        float dh = filtered.Height * scale;

        if (doc.Locked)
        {
            // Heavily pixelate & dim thumbnail so sensitive content is hidden until PIN unlock
            using var tiny = new Bitmap(10, 14, PixelFormat.Format32bppArgb);
            using (var gt = Graphics.FromImage(tiny))
            {
                gt.InterpolationMode = InterpolationMode.Bilinear;
                gt.DrawImage(filtered, 0, 0, tiny.Width, tiny.Height);
            }
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.DrawImage(tiny, (thumbW - dw) / 2f, (thumbH - dh) / 2f, dw, dh);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;

            using var shade = new SolidBrush(Color.FromArgb(165, 15, 23, 42));
            g.FillRectangle(shade, 0, 0, thumbW, thumbH);

            using var iconFont = new Font("Segoe UI", 24f, FontStyle.Bold);
            using var badgeFont = new Font("Segoe UI", 8.5f, FontStyle.Bold);
            using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            using var whiteBrush = new SolidBrush(Color.White);
            g.DrawString("🔒", iconFont, whiteBrush, new RectangleF(0, thumbH * 0.20f, thumbW, 44f), sf);

            using var pillBrush = new SolidBrush(Color.FromArgb(220, 0, 168, 132));
            var pillRect = new RectangleF(16f, thumbH * 0.60f, thumbW - 32f, 24f);
            g.FillRectangle(pillBrush, pillRect);
            g.DrawString("লক করা", badgeFont, whiteBrush, pillRect, sf);
        }
        else
        {
            g.DrawImage(filtered, (thumbW - dw) / 2f, (thumbH - dh) / 2f, dw, dh);
        }

        using var pen = new Pen(doc.Locked ? Color.FromArgb(0, 168, 132) : Color.FromArgb(203, 213, 225), doc.Locked ? 2f : 1f);
        g.DrawRectangle(pen, 0, 0, thumbW - 1, thumbH - 1);
        return thumb;
    }

    [SupportedOSPlatform("windows")]
    public static Bitmap? LoadBitmapNoLock(string path)
    {
        try
        {
            byte[] bytes = File.ReadAllBytes(path);
            using var ms = new MemoryStream(bytes);
            using var img = Image.FromStream(ms);
            return new Bitmap(img);
        }
        catch
        {
            return null;
        }
    }

    public void RenameDocument(string docId, string newTitle)
    {
        var doc = Index.Documents.FirstOrDefault(d => d.Id == docId);
        if (doc == null || string.IsNullOrWhiteSpace(newTitle)) return;
        doc.Title = newTitle.Trim();
        doc.UpdatedAt = DateTime.Now;
        SaveIndex();
    }

    public void MoveDocumentToFolder(string docId, string? folderId)
    {
        var doc = Index.Documents.FirstOrDefault(d => d.Id == docId);
        if (doc == null) return;
        doc.FolderId = folderId;
        doc.UpdatedAt = DateTime.Now;
        SaveIndex();
    }

    public void SetDocumentLocked(string docId, bool locked)
    {
        var doc = Index.Documents.FirstOrDefault(d => d.Id == docId);
        if (doc == null) return;
        doc.Locked = locked;
        doc.UpdatedAt = DateTime.Now;
        SaveIndex();
    }

    public void MoveToTrash(string docId)
    {
        var doc = Index.Documents.FirstOrDefault(d => d.Id == docId);
        if (doc == null) return;
        doc.IsTrashed = true;
        doc.TrashedAt = DateTime.Now;
        SaveIndex();
    }

    public void RestoreFromTrash(string docId)
    {
        var doc = Index.Documents.FirstOrDefault(d => d.Id == docId);
        if (doc == null) return;
        doc.IsTrashed = false;
        doc.TrashedAt = null;
        SaveIndex();
    }

    public void DeletePermanently(string docId) =>
        RemoveDocumentsBeforePurging(doc => doc.Id == docId);

    public void EmptyTrash() => RemoveDocumentsBeforePurging(doc => doc.IsTrashed);

    private void RemoveDocumentsBeforePurging(Predicate<DocRecord> canRemove)
    {
        using var writeLock = AcquireIndexWriteLock();
        EnsureIndexUnchanged();
        var removed = Index.Documents.FindAll(canRemove);
        if (removed.Count == 0) return;
        if (removed.Any(doc => !IsSafeDocId(doc.Id)))
            throw new InvalidDataException("ডকুমেন্টের পরিচয় সঠিক নয়।");

        var next = new VaultIndex
        {
            Folders = Index.Folders,
            Documents = Index.Documents.FindAll(doc => !canRemove(doc))
        };
        // Physical removal is allowed only after the current verified index no longer refers to the document.
        PublishIndex(next, beforeReplace: null);
        Index = next;
        foreach (var doc in removed)
        {
            string dir = Path.Combine(DocsDir, doc.Id);
            try
            {
                if (Directory.Exists(dir) && (File.GetAttributes(dir) & FileAttributes.ReparsePoint) == 0)
                    Directory.Delete(dir, recursive: true);
            }
            catch (IOException) { } // A failed purge can leave unreferenced files, not broken index entries.
            catch (UnauthorizedAccessException) { }
        }
    }

    public FolderRecord CreateFolder(string name)
    {
        var folder = new FolderRecord
        {
            Id = Guid.NewGuid().ToString("N")[..10],
            Name = name.Trim(),
            CreatedAt = DateTime.Now
        };
        Index.Folders.Add(folder);
        SaveIndex();
        return folder;
    }

    public void DeleteFolder(string folderId)
    {
        var folder = Index.Folders.FirstOrDefault(f => f.Id == folderId);
        if (folder == null) return;
        foreach (var d in Index.Documents.Where(d => d.FolderId == folderId))
            d.FolderId = null;
        Index.Folders.Remove(folder);
        SaveIndex();
    }

    public (int ActiveDocs, int TrashedDocs, double TotalMb) GetStorageStats()
    {
        int active = Index.Documents.Count(d => !d.IsTrashed);
        int trashed = Index.Documents.Count(d => d.IsTrashed);
        long totalBytes = 0;
        try
        {
            if (Directory.Exists(RootDir))
            {
                foreach (var fi in new DirectoryInfo(RootDir).EnumerateFiles("*", SearchOption.AllDirectories))
                {
                    totalBytes += fi.Length;
                }
            }
        }
        catch { }
        return (active, trashed, totalBytes / (1024.0 * 1024.0));
    }

    public void ExportBackup(string outputPath)
    {
        var payload = new BackupPayload
        {
            Version = 1,
            ExportedAt = DateTime.Now,
            Settings = Settings,
            Index = Index
        };

        foreach (var doc in Index.Documents)
        {
            string docDir = Path.Combine(DocsDir, doc.Id);
            foreach (var p in doc.Pages)
            {
                string filePath = Path.Combine(docDir, p.FileName);
                if (!File.Exists(filePath)) continue;
                string key = $"{doc.Id}/{p.FileName}";
                payload.PageFilesBase64[key] = Convert.ToBase64String(File.ReadAllBytes(filePath));
            }
        }

        string json = JsonSerializer.Serialize(payload, JsonOpts);
        File.WriteAllText(outputPath, json);
    }

    public int RestoreBackup(string backupPath)
    {
        string json = File.ReadAllText(backupPath);
        var payload = JsonSerializer.Deserialize<BackupPayload>(json, JsonOpts)
            ?? throw new InvalidDataException("ব্যাকআপ ফাইলটি সঠিক নয়।");

        // Detect concurrent changes before this legacy import touches settings or page files.
        // Collision/path validation and transactional import are outside the document save slice.
        using var writeLock = AcquireIndexWriteLock();
        EnsureIndexUnchanged();
        if (payload.Settings != null)
        {
            Settings = payload.Settings;
            SaveSettings();
        }

        int restored = 0;
        if (payload.Index != null)
        {
            foreach (var f in payload.Index.Folders)
            {
                if (!Index.Folders.Any(x => x.Id == f.Id))
                    Index.Folders.Add(f);
            }

            foreach (var d in payload.Index.Documents)
            {
                if (!Index.Documents.Any(x => x.Id == d.Id))
                {
                    Index.Documents.Add(d);
                    restored++;
                }
            }
        }

        if (payload.PageFilesBase64 != null)
        {
            foreach (var kv in payload.PageFilesBase64)
            {
                string[] parts = kv.Key.Split('/');
                if (parts.Length != 2) continue;
                string docDir = GetDocDir(parts[0]);
                string dest = Path.Combine(docDir, parts[1]);
                File.WriteAllBytes(dest, Convert.FromBase64String(kv.Value));
            }
        }

        PublishIndex(Index, beforeReplace: null);
        return restored;
    }
}

internal enum VaultSaveCheckpoint
{
    PageValidated, PagePromoted, IndexValidated, IndexPublished
}
