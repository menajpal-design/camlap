namespace CamLabDesktop;

internal static class ScanBatchQueue
{
    internal const int MaxInputs = 24;
    internal const long Budget = 112L * 1024 * 1024;
    internal sealed record Failure(int Position, string Name, string Reason);
    internal sealed class Result<T> : IDisposable where T : IDisposable
    {
        internal List<T> Pages { get; } = new();
        internal List<Failure> Failures { get; } = new();
        internal int Duplicates { get; set; }
        public void Dispose() { foreach (var page in Pages) page.Dispose(); Pages.Clear(); }
    }

    internal static Result<T> Run<T>(IReadOnlyList<string> files, Func<string, T> process, Func<T, long> retainedBytes,
        IProgress<int>? progress, CancellationToken cancellation) where T : IDisposable
    {
        if (files.Count is < 1 or > MaxInputs) throw new ArgumentException("এক ব্যাচে ১–২৪টি ছবি বেছে নিন।");
        var result = new Result<T>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long used = 0;
        try
        {
            for (int n = 0; n < files.Count; n++)
            {
                cancellation.ThrowIfCancellationRequested();
                try
                {
                    string path = Path.GetFullPath(files[n]);
                    if (!seen.Add(path)) { result.Duplicates++; continue; }
                    if (used >= Budget) throw new InvalidDataException("এই ব্যাচের মেমরি সীমা পূর্ণ।");
                    T page = process(path);
                    bool keep = false;
                    try
                    {
                        cancellation.ThrowIfCancellationRequested();
                        long bytes = retainedBytes(page);
                        if (bytes <= 0 || bytes > Budget - used)
                            throw new InvalidDataException("এই ব্যাচের মেমরি সীমায় পৃষ্ঠাটি রাখা যায়নি।");
                        used += bytes;
                        result.Pages.Add(page);
                        keep = true;
                    }
                    finally { if (!keep) page.Dispose(); }
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or
                    ArgumentException or System.Runtime.InteropServices.ExternalException)
                {
                    result.Failures.Add(new(n + 1, Path.GetFileName(files[n]), ex.Message));
                }
                finally { progress?.Report(n + 1); }
            }
            cancellation.ThrowIfCancellationRequested();
            return result;
        }
        catch { result.Dispose(); throw; }
    }
}
