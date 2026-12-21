using System.Text.RegularExpressions;

namespace DIPlaybox.Core;

public sealed record CharacterCompanion(string Source, string? Member, string Evidence, long? Size = null)
{
    public string Name => Member ?? Path.GetFileName(Source);
    public string Category => Member == null && IsArchive ? "Companion archives" : Evidence.Contains("UI candidate",
        StringComparison.Ordinal) ? "Interface & language" : CharacterFileRole.Describe(Name).Category;
    public string Editor => Member == null &&
        IsArchive ? "Character Asset Workspace" : CharacterFileRole.Describe(Name).Editor;
    public bool IsArchive => Member != null || Path.GetExtension(Source).Equals(".zip",
        StringComparison.OrdinalIgnoreCase);
}

public sealed record CharacterCompanionResult(IReadOnlyList<CharacterCompanion> Files, IReadOnlyList<string> Findings);
/// <summary>Bounded companion lookup, based on the existing DICharacterWorks CharacterArchive research.</summary>
public static class CharacterCompanions
{
    public static string? FindGame(string archive)
    {
        for (var directory = new DirectoryInfo(Path.GetDirectoryName(Path.GetFullPath(archive))!); directory != null;
            directory = directory.Parent)
            if (Directory.Exists(Path.Combine(directory.FullName, "assets", "characters")) && Enumerable.Range(1,
                3).Any(v => File.Exists(Path.Combine(directory.FullName, $"DisneyInfinity{v}.exe"))))
                return directory.FullName;
        return null;
    }

    public static CharacterCompanionResult Scan(string primary, string game)
    {
        var files = new List<CharacterCompanion>();
        var findings = new List<string>();
        string stem = Path.GetFileNameWithoutExtension(primary);
        string suffix = new[]
        {
            "_missiongiver",
            "_pieces",
            "_teamup",
            "_ps_ps",
            "_ps",
            "_mni",
            "_aikart"
        }.FirstOrDefault(s => stem.EndsWith(s, StringComparison.OrdinalIgnoreCase)) ?? "";
        string baseStem = suffix.Length == 0 ? stem : stem[..^suffix.Length];
        string token = baseStem.Split('_').Last();
        var tokenPattern = new Regex(
            "(^|_)" + Regex.Escape(token) + "($|[_.])",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
        );
        string assets = Path.Combine(game, "assets");
        string chars = Path.Combine(assets, "characters");
        string primaryFolder = Path.GetDirectoryName(primary)!;
        foreach (string path in Directory.EnumerateFiles(primaryFolder, "*.zip"))
            if (!path.Equals(primary, StringComparison.OrdinalIgnoreCase) &&
                Path.GetFileNameWithoutExtension(path).StartsWith(baseStem + "_", StringComparison.OrdinalIgnoreCase))
                files.Add(new(path, null, "Character-named sibling archive", new FileInfo(path).Length));
        var referenceNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string? dialogId = null, audio = null, portrait = null;
        var textureIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var primaryTextures = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void MaterialTextures(ArchiveService archive, ArchiveItem item)
        {
            if (item.Size > 64 * 1024 * 1024)
                return;
            try
            {
                foreach (string id in DIResearch.Formats.MtbTextureTable.Read(archive.Read(item)))
                    if (id.Length == 16 && id.All(Uri.IsHexDigit))
                        textureIds.Add(id);
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or NotSupportedException or OverflowException)
            {
                findings.Add("MTB texture lookup: " + item.Name + ": " + ex.Message);
            }
        }

        void ReadDna(ArchiveService archive, ArchiveItem item)
        {
            if (item.Size > LuaDecoder.MaximumBytes)
                return;
            var source = LuaDecoder.Analyze(archive.Read(item)).Source;
            foreach (Match match in Regex.Matches(source, "\\b(?:FileName|ToolSet)\\s*=\\s*\"([^\"/\\\\]+)\""))
            {
                string value = match.Groups[1].Value;
                referenceNames.Add(value + ".lua");
                referenceNames.Add(value + "_toolset.lua");
            }

            string? Value(string field)
            {
                var m = Regex.Match(source, "\\b" + field + "\\s*=\\s*\"([^\"]+)\"");
                return m.Success ? m.Groups[1].Value : null;
            }

            dialogId = Value("DialogID");
            audio = Value("LoadAudio");
            portrait = Value("iconName");
        }

        void Inspect(string path, Action<ArchiveService> inspect)
        {
            if (!File.Exists(path))
            {
                findings.Add("Unavailable: " + Path.GetFileName(path));
                return;
            }

            try
            {
                using var archive = new ArchiveService(path);
                inspect(archive);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
            {
                findings.Add(Path.GetFileName(path) + ": " + ex.Message);
            }
        }

        bool dnaFound = false;
        void FindDna(ArchiveService archive, bool shared)
        {
            foreach (string candidate in new[]
            {
                stem,
                baseStem
            }.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var matches = archive.Items.Where(i => Path.GetFileName(i.Name).Equals(candidate + ".dnax",
                    StringComparison.OrdinalIgnoreCase)).ToArray();
                if (matches.Length > 1)
                {
                    findings.Add("Ambiguous DNA: " + candidate);
                    return;
                }

                if (matches.Length != 1)
                    continue;
                dnaFound = true;
                if (shared)
                    files.Add(new(archive.PathName, matches[0].Name, "Matching actor DNA", matches[0].Size));
                ReadDna(archive, matches[0]);
                return;
            }
        }

        Inspect(primary, a =>
        {
            FindDna(a, false);
            foreach (var item in a.Items)
            {
                if (item.Name.EndsWith(".mtb", StringComparison.OrdinalIgnoreCase))
                    MaterialTextures(a, item);
                if (NativeFormatRegistry.ByExtension(item.Name)?.Family == FormatFamily.Texture)
                    primaryTextures.Add(Path.GetFileName(item.Name));
            }
        });
        foreach (var sibling in files.Where(f => f.Member == null && f.IsArchive).ToArray())
            Inspect(sibling.Source, archive =>
            {
                foreach (var item in archive.Items.Where(i => i.Name.EndsWith(".mtb",
                    StringComparison.OrdinalIgnoreCase)))
                    MaterialTextures(archive, item);
            });
        if (!dnaFound)
            Inspect(Path.Combine(chars, "characters.zip"), a => FindDna(a, true));
        if (!dnaFound)
            findings.Add("No unique matching DNA located.");
        string core = Path.Combine(assets, "gamedb", "core", "core.zip");
        Inspect(core, archive =>
        {
            foreach (var item in archive.Items.Where(i => i.Name.EndsWith(".lua", StringComparison.OrdinalIgnoreCase)))
            {
                string leaf = Path.GetFileName(item.Name);
                bool direct = referenceNames.Contains(leaf);
                if (direct || (token.Length >= 3 && tokenPattern.IsMatch(leaf)))
                    files.Add(new(
                            core,
                            item.Name,
                            direct ? "DNA progression / toolset reference" : "Character-name candidate",
                            item.Size
                        ));
            }
        });
        foreach (string sub in new[]
        {
            "icons",
            "virtualreadercharacters"
        }

        )
        {
            string path = Path.Combine(assets, "ui", sub, sub + ".zip");
            if (!File.Exists(path))
                continue;
            Inspect(path, archive =>
            {
                foreach (var item in archive.Items.Where(i => (portrait != null &&
                    Path.GetFileNameWithoutExtension(i.Name).Equals(Path.GetFileName(portrait),
                    StringComparison.OrdinalIgnoreCase)) || (token.Length >= 3 &&
                    tokenPattern.IsMatch(Path.GetFileName(i.Name)))))
                {
                    files.Add(new(path, item.Name, "Character portrait / UI candidate", item.Size));
                    if (item.Name.EndsWith(".mtb", StringComparison.OrdinalIgnoreCase))
                        MaterialTextures(archive, item);
                }
            });
        }

        // Resolve only exact opaque TEXB IDs in the same installation's texture shards.
        string textureFolder = Path.Combine(assets, "textures");
        foreach (var group in textureIds.GroupBy(id => id[..2], StringComparer.OrdinalIgnoreCase))
        {
            var wanted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string id in group)
                foreach (string extension in new[]
                {
                    ".tbody",
                    ".tstream"
                }

                )
                {
                    string name = id + extension;
                    if (primaryTextures.Contains(name))
                        continue;
                    string path = Path.Combine(textureFolder, name);
                    if (File.Exists(path))
                        files.Add(new(path, null, "Exact MTB texture reference", new FileInfo(path).Length));
                    else
                        wanted.Add(name);
                }

            string shard = Path.Combine(textureFolder, group.Key + ".zip");
            if (wanted.Count == 0 || !File.Exists(shard))
                continue;
            Inspect(shard, archive =>
            {
                foreach (var item in archive.Items.Where(i => wanted.Contains(Path.GetFileName(i.Name))))
                    files.Add(new(shard, item.Name, "Exact MTB texture reference", item.Size));
            });
        }

        string sound = Path.Combine(assets, "sound");
        if (Directory.Exists(sound))
            foreach (string path in Directory.EnumerateFiles(sound, "*", SearchOption.AllDirectories))
            {
                string leaf = Path.GetFileName(path), fileStem = Path.GetFileNameWithoutExtension(leaf);
                if ((audio != null && (fileStem.Equals(audio, StringComparison.OrdinalIgnoreCase) ||
                    fileStem.StartsWith(audio + "_", StringComparison.OrdinalIgnoreCase))) || (dialogId != null &&
                    fileStem.Equals(dialogId, StringComparison.OrdinalIgnoreCase)) || (token.Length >= 3 &&
                    tokenPattern.IsMatch(leaf)))
                    files.Add(new(path, null, "DNA audio or character-name candidate", new FileInfo(path).Length));
            }

        findings.Add("Base installation lookup. Name candidates are possible companions; shared dependencies and active mod overrides may require further analysis.");
        return new(files.DistinctBy(f => (f.Source, f.Member)).ToArray(), findings);
    }
}
