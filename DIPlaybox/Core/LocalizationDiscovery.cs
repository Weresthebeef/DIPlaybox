using System.Text;

namespace DIPlaybox.Core;

/// <summary>
/// Read-only discovery of localization keys in game assets.
/// This is intentionally NOT a localization file parser: hits can be references
/// rather than definitions. Supports ordinary/DI archives through ArchiveService.
/// </summary>
public static class LocalizationDiscovery
{
    public sealed record Match(string File, string? ArchiveMember, string Key,
        string Encoding, int ByteOffset, string Context);

    public sealed record Report(IReadOnlyList<Match> Matches, int FilesExamined,
        int ArchivesExamined, int FilesSkipped, IReadOnlyList<string> Warnings);

    private const long MaxLooseFile = 32L * 1024 * 1024;
    private const long MaxEntry = 8L * 1024 * 1024;
    private const int MaxMatches = 3000;
    private const int MaxWarnings = 100;
    // Guard scans by relevant candidate files, not by every asset visited.
    // A Disney Infinity install can contain tens of thousands of unrelated
    // textures, sound chunks and other assets before its language resources.
    private const int MaxCandidateFiles = 100000;
    private static readonly string[] CandidateExtensions =
    {
        ".lua", ".txt", ".xml", ".json", ".csv", ".tsv", ".loc", ".lang",
        ".strings", ".bin", ".dat", ".dct", ".lng", ".res", ".db",
        ".ini", ".yaml", ".yml", ".po", ".pot"
    };

    public static Task<Report> ScanAsync(string root, IEnumerable<string> keys,
        IProgress<string>? progress = null, CancellationToken cancel = default) =>
        Task.Run(() => Scan(root, keys, progress, cancel), cancel);

    public static Report Scan(string root, IEnumerable<string> keys,
        IProgress<string>? progress = null, CancellationToken cancel = default)
    {
        string full = Path.GetFullPath(root);
        if (!Directory.Exists(full))
            throw new DirectoryNotFoundException(full);
        string[] needles = keys.Select(x => x.Trim()).Where(x => x.Length is >= 3 and <= 200)
            .Distinct(StringComparer.Ordinal).ToArray();
        if (needles.Length == 0)
            throw new ArgumentException("Provide at least one localization key of 3+ characters.");
        if (needles.Length > 250)
            throw new ArgumentException("Search supports at most 250 keys per scan.");

        var matches = new List<Match>();
        var warnings = new List<string>();
        int files = 0, archives = 0, skipped = 0;
        int visited = 0;
        void Warn(string message)
        {
            skipped++;
            if (warnings.Count < MaxWarnings)
                warnings.Add(message);
        }

        // Keep filename discovery safe when a tree contains inaccessible directories.
        var queue = new Queue<string>();
        queue.Enqueue(full);
        while (queue.Count > 0)
        {
            cancel.ThrowIfCancellationRequested();
            string dir = queue.Dequeue();
            string[] subdirs, paths;
            try
            {
                subdirs = Directory.GetDirectories(dir);
                paths = Directory.GetFiles(dir);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Warn(dir + ": " + ex.Message);
                continue;
            }
            foreach (string sub in subdirs)
            {
                try
                {
                    if ((File.GetAttributes(sub) & FileAttributes.ReparsePoint) == 0)
                        queue.Enqueue(sub);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Warn(sub + ": " + ex.Message);
                }
            }
            foreach (string path in paths)
            {
                cancel.ThrowIfCancellationRequested();
                visited++;
                string ext = Path.GetExtension(path);
                bool archiveCandidate = ext.Equals(".zip", StringComparison.OrdinalIgnoreCase);
                bool looseCandidate = CandidateExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase);
                // Skipping irrelevant files must not count toward the scan cap.
                if (!archiveCandidate && !looseCandidate)
                    continue;
                if (files >= MaxCandidateFiles)
                {
                    warnings.Add($"Stopped at the {MaxCandidateFiles:N0} candidate-file limit " +
                        $"after visiting {visited:N0} file paths. Search a smaller folder for complete results.");
                    return new Report(matches, files, archives, skipped, warnings);
                }
                files++;
                try
                {
                    long size = new FileInfo(path).Length;
                    if (archiveCandidate)
                    {
                        if (++archives % 25 == 1)
                            progress?.Report($"Scanning archive {archives}: {Path.GetFileName(path)}");
                        using var archive = new ArchiveService(path);
                        foreach (ArchiveItem item in archive.Items)
                        {
                            cancel.ThrowIfCancellationRequested();
                            if (item.Name.EndsWith('/') || item.Size <= 0)
                                continue;
                            // Check all small entries because some localization formats
                            // are binary and have no recognized extension.
                            if (item.Size > MaxEntry)
                            {
                                skipped++;
                                continue;
                            }
                            if (matches.Count >= MaxMatches)
                                break;
                            try
                            {
                                SearchBytes(archive.Read(item), path, item.Name, needles, matches);
                            }
                            catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException)
                            {
                                Warn(path + " :: " + item.Name + ": " + ex.Message);
                            }
                        }
                    }
                    else if (looseCandidate && size > 0 && size <= MaxLooseFile)
                    {
                        if (files % 100 == 0)
                            progress?.Report($"Scanned {files:N0} candidates from {visited:N0} paths...");
                        SearchBytes(File.ReadAllBytes(path), path, null, needles, matches);
                    }
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or
                    UnauthorizedAccessException or NotSupportedException)
                {
                    Warn(path + ": " + ex.Message);
                }
                if (matches.Count >= MaxMatches)
                {
                    warnings.Add("Stopped at the 3,000-match safety limit.");
                    return new Report(matches, files, archives, skipped, warnings);
                }
            }
        }
        return new Report(matches, files, archives, skipped, warnings);
    }

    private static void SearchBytes(byte[] bytes, string file, string? member,
        string[] keys, List<Match> result)
    {
        foreach (string key in keys)
        {
            // ASCII-like key identifiers can be embedded in binary resources.
            // UTF-16LE versions are also common. A hit is not proof of a definition.
            foreach (var variant in new[] {
                (Name: "UTF-8/ASCII", Data: Encoding.UTF8.GetBytes(key), Step: 1),
                (Name: "UTF-16LE", Data: Encoding.Unicode.GetBytes(key), Step: 2),
                (Name: "UTF-16BE", Data: Encoding.BigEndianUnicode.GetBytes(key), Step: 2)
            })
            {
                int at = 0;
                while (at <= bytes.Length - variant.Data.Length)
                {
                    int found = bytes.AsSpan(at).IndexOf(variant.Data);
                    if (found < 0)
                        break;
                    found += at;
                    int contextStart = Math.Max(0, found - 48 * variant.Step);
                    int contextEnd = Math.Min(bytes.Length, found + variant.Data.Length + 80 * variant.Step);
                    string context;
                    try
                    {
                        Encoding encoding = variant.Step == 1 ? Encoding.Latin1 :
                            variant.Name == "UTF-16LE" ? Encoding.Unicode : Encoding.BigEndianUnicode;
                        context = encoding.GetString(bytes, contextStart, contextEnd - contextStart)
                            .Replace('\0', ' ').Replace('\r', ' ').Replace('\n', ' ');
                        context = new string(context.Select(c => char.IsControl(c) ? ' ' : c).ToArray());
                    }
                    catch { context = "(binary data)"; }
                    result.Add(new Match(file, member, key, variant.Name, found,
                        context.Length > 210 ? context[..210] : context));
                    if (result.Count >= MaxMatches)
                        return;
                    at = found + Math.Max(1, variant.Data.Length);
                }
            }
        }
    }
}
