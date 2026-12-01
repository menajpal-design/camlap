using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text.Json;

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

    public static readonly string[] BuiltInTags =
    {
        "আইডি কার্ড",
        "আইডি ফটো",
        "বই",
        "রসিদ",
        "অফিশিয়াল"
    };

    public DocumentStore()
    {
        string baseDownloads = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "Downloads", "camlab", "vault");
        RootDir = baseDownloads;
        DocsDir = Path.Combine(RootDir, "docs");
        IndexPath = Path.Combine(RootDir, "camlab_docs.json");
        SettingsPath = Path.Combine(RootDir, "camlab_settings.json");

        Directory.CreateDirectory(RootDir);
        Directory.CreateDirectory(DocsDir);

        Load();
    }

    public void Load()
    {
        try
        {
            if (File.Exists(IndexPath))
            {
                string json = File.ReadAllText(IndexPath);
                Index = JsonSerializer.Deserialize<VaultIndex>(json, JsonOpts) ?? new VaultIndex();
            }
        }
        catch
        {
            Index = new VaultIndex();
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
        Directory.CreateDirectory(RootDir);
        string json = JsonSerializer.Serialize(Index, JsonOpts);
        File.WriteAllText(IndexPath, json);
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
        DocRecord? doc = string.IsNullOrWhiteSpace(existingDocId)
            ? null
            : Index.Documents.FirstOrDefault(d => d.Id == existingDocId);

        if (doc == null)
        {
            doc = new DocRecord
            {
                Id = Guid.NewGuid().ToString("N")[..12],
                CreatedAt = DateTime.Now
            };
            Index.Documents.Insert(0, doc);
        }

        doc.Title = string.IsNullOrWhiteSpace(title) ? BuildDefaultDocTitle() : title.Trim();
        doc.FolderId = folderId;
        doc.Tags = tags != null ? new List<string>(tags) : new List<string>();
        doc.UpdatedAt = DateTime.Now;
        doc.IsTrashed = false;
        doc.TrashedAt = null;

        string docDir = GetDocDir(doc.Id);

        // Clean old page files
        try
        {
            foreach (string oldFile in Directory.GetFiles(docDir, "page_*.jpg"))
            {
                try { File.Delete(oldFile); } catch { }
            }
        }
        catch { }

        doc.Pages.Clear();
        ImageCodecInfo jpgCodec = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
        using var encParams = new EncoderParameters(1);
        encParams.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 90L);

        for (int i = 0; i < rawPages.Count; i++)
        {
            string fileName = $"page_{i + 1:000}.jpg";
            string fullPath = Path.Combine(docDir, fileName);
            rawPages[i].Save(fullPath, jpgCodec, encParams);

            doc.Pages.Add(new DocPageRecord
            {
                FileName = fileName,
                FilterMode = i < filterModes.Count ? filterModes[i] : Settings.DefaultFilter,
                Brightness = i < brightnessList.Count ? brightnessList[i] : 0,
                Contrast = i < contrastList.Count ? contrastList[i] : 0
            });
        }

        SaveIndex();
        return doc;
    }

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

    public void DeletePermanently(string docId)
    {
        var doc = Index.Documents.FirstOrDefault(d => d.Id == docId);
        if (doc == null) return;
        Index.Documents.Remove(doc);
        string dir = Path.Combine(DocsDir, doc.Id);
        try
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
        catch { }
        SaveIndex();
    }

    public void EmptyTrash()
    {
        var trashed = Index.Documents.Where(d => d.IsTrashed).ToList();
        foreach (var doc in trashed)
        {
            Index.Documents.Remove(doc);
            string dir = Path.Combine(DocsDir, doc.Id);
            try
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
            catch { }
        }
        SaveIndex();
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

        SaveIndex();
        return restored;
    }
}
