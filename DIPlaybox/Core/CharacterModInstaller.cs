using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DIPlaybox.Core;

public static class CharacterModInstaller
{
    public static void Restore(string receiptPath, string gameFolder)
    {
        if (Process.GetProcessesByName("DisneyInfinity3").Length != 0)
            throw new InvalidOperationException("Close Disney Infinity before restoring.");
        string game = Path.GetFullPath(gameFolder), backup = Path.GetDirectoryName(Path.GetFullPath(receiptPath))!;
        string relative = Path.GetRelativePath(game, backup).Replace('\\', '/');
        if (!relative.StartsWith(".di-playbox-backups/", StringComparison.Ordinal) || Within(game, relative) != backup)
            throw new InvalidDataException("Choose an installation receipt inside this game's .di-playbox-backups folder.");
        using var doc = JsonDocument.Parse(File.ReadAllText(receiptPath));
        var top = doc.RootElement;
        if (!string.Equals(top.GetProperty("game").GetString(), game, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Receipt belongs to another game folder.");
        var plan = top.GetProperty("plan").Deserialize<CharacterInstallPlan>() ?? throw new InvalidDataException("Invalid restore plan.");
        if (plan.Folder != "zz_diunlock_" + plan.ModId.Replace('.', '_').Replace('-', '_'))
            throw new InvalidDataException("Invalid restore folder.");
        string dest = Within(Path.Combine(game, "mods"), plan.Folder);
        foreach (var file in plan.Files)
        {
            if (!file.Key.StartsWith(plan.Folder + "/", StringComparison.Ordinal))
                throw new InvalidDataException("Invalid restore member.");
            string current = Within(dest, file.Key[(plan.Folder.Length + 1)..]);
            if (!File.Exists(current) || CharacterModBuilder.Sha(File.ReadAllBytes(current)) != file.Value)
                throw new InvalidDataException("Installed mod changed since installation; restore needs manual review.");
        }

        foreach (var patch in plan.StartupPatches)
        {
            if (!(patch.Target == "assets/sound/bankloads.bdp" || Regex.IsMatch(patch.Target,
                @"^mods/[^/]+/(assets/)?sound/bankloads\.bdp$")))
                throw new InvalidDataException("Invalid restore target.");
            if (CharacterModBuilder.Sha(File.ReadAllBytes(Within(game, patch.Target))) != patch.AfterSha256 ||
                CharacterModBuilder.Sha(File.ReadAllBytes(Within(backup, "original/" +
                patch.Target))) != patch.BeforeSha256)
                throw new InvalidDataException("Audio files changed since installation; restore needs manual review.");
        }

        string removed = Within(backup, "removed-mod");
        if (Directory.Exists(removed))
            throw new InvalidOperationException("This backup was already restored.");
        Directory.Move(dest, removed);
        if (top.GetProperty("previousMod").GetBoolean())
            Directory.Move(Within(backup, "previous-mod"), dest);
        foreach (var patch in plan.StartupPatches)
            File.Copy(Within(backup, "original/" + patch.Target), Within(game, patch.Target), true);
    }

    public static string Within(string root, string relative)
    {
        if (string.IsNullOrEmpty(relative) || relative.Contains(':') || relative.Contains('\\') ||
            relative.StartsWith('/') || relative.Split('/').Any(p => p is ".." or "." or ""))
            throw new InvalidDataException("Unsafe package path: " + relative);
        string full = Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar))), prefix =
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar;
        if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Package path escapes destination.");
        string? at = Path.GetDirectoryName(full);
        while (at != null && at.Length >= Path.GetFullPath(root).Length)
        {
            if (Directory.Exists(at) && (File.GetAttributes(at) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("Destination contains a directory link: " + at);
            at = Path.GetDirectoryName(at);
        }

        if (File.Exists(full) && (File.GetAttributes(full) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("Destination is a file link.");
        return full;
    }

    public static string Install(string package, string gameFolder)
    {
        string game = Path.GetFullPath(gameFolder);
        if (!File.Exists(Path.Combine(game, "DisneyInfinity3.exe")) || !File.Exists(Path.Combine(game,
            "CrabeLoader.asi")))
            throw new InvalidDataException("Select a game folder with DisneyInfinity3.exe and CrabeLoader.asi.");
        if (Process.GetProcessesByName("DisneyInfinity3").Length != 0)
            throw new InvalidOperationException("Close Disney Infinity before installing.");
        using var zip = ZipFile.OpenRead(package);
        if (zip.Entries.Count > 100000 || zip.Entries.GroupBy(e => e.FullName,
            StringComparer.OrdinalIgnoreCase).Any(g => g.Count() != 1))
            throw new InvalidDataException("Duplicate entries or oversized package.");
        var entry = zip.GetEntry("di-playbox-install.json") ?? throw new InvalidDataException("This is not a DIPlaybox character package.");
        if (entry.Length > 4 * 1024 * 1024)
            throw new InvalidDataException("Install manifest too large.");
        CharacterInstallPlan plan;
        using (var reader = new StreamReader(entry.Open()))
            plan = JsonSerializer.Deserialize<CharacterInstallPlan>(reader.ReadToEnd()) ?? throw new InvalidDataException("Empty install plan.");
        if (plan.Format != 1 || !Regex.IsMatch(plan.ModId, @"^[a-z0-9]+(\.[a-z0-9-]+)+$") ||
            plan.Folder != "zz_diunlock_" + plan.ModId.Replace('.', '_').Replace('-', '_') || plan.Files.Count == 0)
            throw new InvalidDataException("Invalid package identity.");
        long total = 0;
        var payload = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        byte[] Read(string name, string expected)
        {
            _ = Within(Path.GetTempPath(), name);
            var e = zip.GetEntry(name) ?? throw new InvalidDataException("Missing payload: " + name);
            total += e.Length;
            if (e.Length > 512L * 1024 * 1024 || total > 2L * 1024 * 1024 * 1024)
                throw new InvalidDataException("Package exceeds size limit.");
            using var input = e.Open();
            using var ms = new MemoryStream();
            input.CopyTo(ms);
            byte[] bytes = ms.ToArray();
            if (CharacterModBuilder.Sha(bytes) != expected)
                throw new InvalidDataException("Package hash mismatch: " + name);
            return bytes;
        }

        foreach (var file in plan.Files)
        {
            if (!file.Key.StartsWith(plan.Folder + "/", StringComparison.Ordinal))
                throw new InvalidDataException("File outside mod folder.");
            payload.Add(file.Key, Read(file.Key, file.Value));
        }

        foreach (var source in plan.Sources)
        {
            string path = Within(game, source.Key);
            if (!File.Exists(path) || CharacterModBuilder.Sha(File.ReadAllBytes(path)) != source.Value)
                throw new InvalidDataException("Source archive changed since export: " + source.Key +
                    ". Re-export for this installation.");
        }

        var activeAssets = new CharacterAssets(new CharacterProject { GameFolder = game });
        foreach (string archive in new[]
        {
            "characters/characters.zip",
            "ui/icons/icons.zip"
        }

        )
        {
            string source = Path.GetRelativePath(game, activeAssets.Effective(archive)).Replace('\\', '/');
            if (!plan.Sources.ContainsKey(source))
                throw new InvalidDataException("Active archive overrides changed since export. Re-export for this installation.");
            if (source.StartsWith("mods/", StringComparison.OrdinalIgnoreCase) &&
                StringComparer.Ordinal.Compare(source.Split('/')[1], plan.Folder) > 0)
                throw new InvalidDataException("Another mod would override this package: " + archive);
        }

        var startup = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var patch in plan.StartupPatches)
        {
            if (!(patch.Target == "assets/sound/bankloads.bdp" || Regex.IsMatch(patch.Target,
                @"^mods/[^/]+/(assets/)?sound/bankloads\.bdp$")) || !patch.Payload.StartsWith("startup-patches/",
                StringComparison.Ordinal))
                throw new InvalidDataException("Unexpected startup target.");
            string target = Within(game, patch.Target);
            if (!File.Exists(target) || CharacterModBuilder.Sha(File.ReadAllBytes(target)) != patch.BeforeSha256)
                throw new InvalidDataException("Startup audio changed since export: " + patch.Target +
                    ". Re-export first.");
            startup.Add(patch.Target, Read(patch.Payload, patch.AfterSha256));
        }

        string manifestKey = plan.Folder + "/mod.json";
        using (var manifest = JsonDocument.Parse(payload[manifestKey]))
            if (manifest.RootElement.GetProperty("id").GetString() != plan.ModId)
                throw new InvalidDataException("Mod manifest does not match package.");
        string mods = Path.Combine(game, "mods"), dest = Within(mods, plan.Folder);
        Directory.CreateDirectory(mods);
        foreach (string dir in Directory.GetDirectories(mods))
        {
            string m = Path.Combine(dir, "mod.json");
            if (!File.Exists(m))
                continue;
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(m));
                if (doc.RootElement.TryGetProperty("id", out var id) && id.GetString() == plan.ModId &&
                    !dir.Equals(dest, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("The same mod ID is installed in another folder: " + dir);
            }
            catch (JsonException)
            {
            }
        }

        if (Directory.Exists(dest))
        {
            string m = Path.Combine(dest, "mod.json");
            if (!File.Exists(m))
                throw new InvalidDataException("Target folder exists without a mod manifest.");
            using var doc = JsonDocument.Parse(File.ReadAllText(m));
            if (doc.RootElement.GetProperty("id").GetString() != plan.ModId)
                throw new InvalidDataException("Target belongs to another mod.");
        }

        string backup = Within(
            game,
            ".di-playbox-backups/" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")
        );
        Directory.CreateDirectory(backup);
        // Stage all content and original audio before changing the install.
        string staged = Path.Combine(backup, "staged-mod");
        Directory.CreateDirectory(staged);
        foreach (var file in payload)
        {
            string target = Within(staged, file.Key[(plan.Folder.Length + 1)..]);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.WriteAllBytes(target, file.Value);
        }

        foreach (var patch in plan.StartupPatches)
        {
            string saved = Within(backup, "original/" + patch.Target);
            Directory.CreateDirectory(Path.GetDirectoryName(saved)!);
            File.Copy(Within(game, patch.Target), saved);
        }

        string previous = Path.Combine(backup, "previous-mod");
        bool hadPrevious = Directory.Exists(dest), activated = false;
        try
        {
            if (hadPrevious)
                Directory.Move(dest, previous);
            Directory.Move(staged, dest);
            activated = true;
            foreach (var patch in plan.StartupPatches)
            {
                string target = Within(game, patch.Target);
                File.WriteAllBytes(target, startup[patch.Target]);
                if (CharacterModBuilder.Sha(File.ReadAllBytes(target)) != patch.AfterSha256)
                    throw new IOException("Audio readback failed.");
            }

            File.WriteAllText(
                Path.Combine(backup, "installation.json"),
                JsonSerializer.Serialize(
                    new
                    {
                        plan,
                        game,
                        destination = dest,
                        previousMod = hadPrevious,
                        gameplayTested = false
                    },
                    CharacterProject.JsonOptions
                )
            );
            return backup;
        }
        catch
        {
            foreach (var patch in plan.StartupPatches)
                File.Copy(Within(backup, "original/" + patch.Target), Within(game, patch.Target), true);
            if (activated && Directory.Exists(dest))
                Directory.Move(dest, Path.Combine(backup, "failed-mod"));
            if (hadPrevious && Directory.Exists(previous))
                Directory.Move(previous, dest);
            throw;
        }
    }
}
