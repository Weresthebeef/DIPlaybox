using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace DIPlaybox.Core;

public sealed record StartupPatch(string Target, string Payload, string BeforeSha256, string AfterSha256);
public sealed record CharacterInstallPlan(
    int Format,
    string Folder,
    string ModId,
    List<StartupPatch> StartupPatches,
    Dictionary<string, string> Files,
    Dictionary<string, string> Sources
);
public static class CharacterModBuilder
{
    public static string Sha(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    public static string Lua(string value) => "\"" + string.Concat(value.Select(c => c switch
    {
        '\\' => "\\\\",
        '"' => "\\\"",
        '\n' =>
        "\\n",
        '\r' => "\\r",
        '\t' => "\\t",
        _ when c < 32 => "\\" + ((int)c).ToString("D3"),
        _ => c.ToString()
    })) + "\"";
    public static string[] Lines(string text) => text.Split(new[] { '\r', '\n' },
        StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    public static void ResourcePath(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.StartsWith('/') || value.Contains('\\') || value.Contains(':') ||
            value.Split('/').Any(p => p is ".." or "." or "") || !Regex.IsMatch(value,
            @"^[A-Za-z0-9_./-]+$"))
            throw new InvalidDataException("Invalid resource path: " + value);
    }
    public static List<string> Validate(CharacterProject p)
    {
        if (!Regex.IsMatch(p.ModId,
            @"^[a-z0-9]+(\.[a-z0-9-]+)+$"))
            throw new InvalidDataException("Mod ID must look like local.unlock-luigi (no underscores).");
        if (!Regex.IsMatch(p.ActorName,
            @"^[A-Za-z0-9_]+$"))
            throw new InvalidDataException("Enter an engine actor name using letters, digits and underscores.");
        if (string.IsNullOrWhiteSpace(p.DisplayName) || string.IsNullOrWhiteSpace(p.ModName) || !Version.TryParse(p.Version,
            out _))
            throw new InvalidDataException("Enter a display name, mod name and numeric version.");
        if (!string.IsNullOrEmpty(p.SkuId) && (!uint.TryParse(p.SkuId, out uint sku) ||
            sku == 0))
            throw new InvalidDataException("SKU must be a positive numeric string, or blank.");
        if (!File.Exists(Path.Combine(p.GameFolder,
            "DisneyInfinity3.exe")))
            throw new InvalidDataException("Choose a PC game folder containing DisneyInfinity3.exe.");
        ResourcePath(p.DnaPath);
        ResourcePath(p.ModelEntity);
        if (!p.DnaPath.StartsWith("characters/", StringComparison.OrdinalIgnoreCase) || !p.DnaPath.EndsWith(".dnax",
            StringComparison.OrdinalIgnoreCase) || !p.ModelEntity.StartsWith("characters/",
            StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("DNA and model paths must be under characters/.");
        var assets = new CharacterAssets(p);
        byte[] dna = assets.ReadMember("characters/characters.zip", p.DnaPath);
        foreach (string archive in new[] { "characters/characters.zip", "ui/icons/icons.zip" })
        {
            string relative = Path.GetRelativePath(assets.Game, assets.Effective(archive)).Replace('\\', '/');
            if (relative.StartsWith("mods/", StringComparison.OrdinalIgnoreCase) &&
                StringComparer.Ordinal.Compare(relative.Split('/')[1],
                Folder(p)) > 0)
                throw new InvalidDataException("Another mod sorts after the generated folder and would override " + archive + ". Disable that conflicting archive override before exporting.");
        }
        var changes = Fields(p);
        _ = NativeDnaEditor.Edit(dna, changes);
        string modelArchive = p.ModelEntity + ".zip";
        string modelLeaf = Path.GetFileName(p.ModelEntity) + ".oct";
        _ = assets.ReadMember(modelArchive, modelLeaf);
        if (p.ProgressionTree != "")
        {
            ResourcePath(p.ProgressionTree);
            if (p.ProgressionTree.Contains('/'))
                throw new InvalidDataException("Progression uses a filename stem, not a path.");
            _ = assets.ReadMember("gamedb/core/core.zip", p.ProgressionTree + ".lua");
        }
        foreach (string item in Lines(p.PreloadFiles).Concat(Lines(p.PreloadIncludes)))
        if (item.Length > 512 ||
            item.Contains("..") || item.Contains(':') || item.Contains('\\') ||
            item.Contains('"'))
            throw new InvalidDataException("Invalid preload record: " + item);
        if (p.PortraitImageFile != "")
            _ = CharacterAssets.PortraitDds(p.PortraitImageFile);
        else
        {
            ResourcePath(p.PortraitResource);
            if (p.PortraitResource.Contains('/'))
                throw new InvalidDataException("Portrait resource must be a name without directories.");
            byte[] descriptor = assets.ReadMember("ui/icons/icons.zip", p.PortraitResource + ".mtb");
            _ = assets.Texture(CharacterAssets.TextureId(descriptor));
        }
        if (p.LoadAudio != "")
        {
            ResourcePath(p.LoadAudio);
            if (p.LoadAudio.Contains('/') || p.LoadAudio.EndsWith(".bnk",
                StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("LoadAudio uses a bank name without .bnk.");
            byte[] bank = File.ReadAllBytes(assets.Effective("sound/" + p.LoadAudio.ToLowerInvariant() + ".bnk"));
            if (!DiPackageWriter.Crypt(bank).AsSpan(0,
            4).SequenceEqual("BKHD"u8))
                throw new InvalidDataException("Unsupported main sound bank.");
        }
        if (Lines(p.AudioDependencies).Length > 0 &&
            p.LoadAudio == "")
            throw new InvalidDataException("Specify LoadAudio when setting audio dependencies.");
        foreach (string dep in Lines(p.AudioDependencies))
        {
            ResourcePath(dep);
            if (dep.Contains('/'))
                throw new InvalidDataException("Audio dependencies are filenames, not paths.");
            string ext = Path.GetExtension(dep).ToLowerInvariant();
            string relative = ext switch
            {
                ".bnk" => "sound/" + dep,
                ".dlg" => "sound/dialog/" + dep,
                ".dbnk" => "sound/dialog/enu/" + dep,
                _ =>
                throw new InvalidDataException("Dependency must be .bnk, .dlg or .dbnk.")
            };
            if (!File.Exists(assets.Effective(relative.ToLowerInvariant())))
                throw new FileNotFoundException("Audio dependency not found: " + relative);
        }
        var notes = new List<string>{
            "Structural checks passed. Driving, portraits, dialogue triggers and stability require an in-game test.",
            "Archive copies include the currently active mods' content. Export for the same game/mod configuration."
        };
        if (p.ProgressionTree == "")
            notes.Add("No dedicated skill tree selected.");
        if (p.LoadAudio != "")
            notes.Add("Audio bank selection does not create missing voice lines or event mappings.");
        if (p.SkuId != "")
            notes.Add("Manual SKU: check for collisions with your other mods; the loader performs final allocation checks.");
        return notes;
    }
    private static Dictionary<string, string> Fields(CharacterProject p)
    {
        var result = new Dictionary<string, string>();
        if (p.LoadAudio != "")
            result["LoadAudio"] = p.LoadAudio;
        if (p.DialogueId != "")
            result["DialogID"] = p.DialogueId;
        // HUD and roster share the existing resource or a generated packed icon.
        result["iconName"] = "ui/icons/" + Icon(p);
        return result;
    }
    public static string Icon(CharacterProject p) => p.PortraitImageFile == "" &&
        p.PortraitResource.StartsWith("HUD_PlayerIcons_",
        StringComparison.OrdinalIgnoreCase) ? p.PortraitResource : "hud_playericons_" + p.ActorName.ToLowerInvariant();
    public static string Folder(CharacterProject p) => "zz_diunlock_" + p.ModId.Replace('.', '_').Replace('-', '_');
    private static void Put(string root, string relative, byte[] bytes)
    {
        string path = Path.Combine(root,
        relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
    }
    private static void Text(string root, string relative, string text) => Put(root, relative,
        new UTF8Encoding(false).GetBytes(text));
    public static List<string> Export(CharacterProject p, string outputZip)
    {
        var notes = Validate(p);
        var assets = new CharacterAssets(p);
        string stage = Path.Combine(Path.GetTempPath(),
            "DIPlayboxUnlock_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        try
        {
            string folder = Folder(p), mod = Path.Combine(stage, folder);
            Directory.CreateDirectory(mod);
            Text(
                mod,
                "mod.json",
                JsonSerializer.Serialize(
                    new
                    {
                        manifestVersion = 1,
                        id = p.ModId,
                        name = p.ModName,
                        version = p.Version,
                        minLoaderVersion = "1.1.0",
                        author =
                        p.Author,
                        description =
                        "Existing native character unlock. Exported by DIPlaybox; gameplay verification required.",
                        entry = "main.lua"
                    },
                    CharacterProject.JsonOptions
                )
            );
            string declaration = "if not Crabe.VirtualReader.findCharacter(" + Lua(p.ActorName) +
                ") then\nCrabe.VirtualReader.exposeCharacter({\n Name = " + Lua(p.ActorName) + ",\n DisplayName = " +
                Lua(p.DisplayName) + ",\n Icon = " + Lua(Icon(p)) + ",\n MetaData = " + Lua(p.Metadata) + ",\n Description = " +
                Lua(p.DescriptionKey) + ",\n ProgressionTree = " + Lua(p.ProgressionTree) + ",\n" +
                (p.SkuId == "" ? "" : " sku_id = " + Lua(p.SkuId) + ",\n") + "})\nend\n";
            Text(mod, "characters/" + p.ActorName + ".lua", declaration);
            Text(
                mod,
                "main.lua",
                "Crabe.Menu.register({label=" + Lua("Play as " + p.DisplayName) +
                    ",action=function()\n local row=Crabe.VirtualReader.findCharacter(" + Lua(p.ActorName) +
                    ")\n local sku=(row and row.sku_id) or Crabe.VirtualReader.skuForName(" + Lua(p.ActorName) +
                    ")\n" +
                        " if not sku then return \"Registration unavailable; restart the game.\" end\n" +
                        " local ok,err=pcall(Game.SetCharacter,sku,\"loadout\")\n" +
                        " if not ok then Crabe.write(tostring(err));return \"Enter a Toy Box before selecting this character.\" end\n" +
                        " return \"Character requested; gameplay must be tested.\"\n" +
                        "end})\n" +
                        "Crabe.write(" + Lua("[" + p.ModName + "] loaded " + p.Version) + ")\n"
            );
            Text(
                mod,
                "skilltrees/ActorList.patch",
                "if Data and Data.DBName==\"ActorList\" and Data.Records then\n" +
                    " local recs=Data.Records; local found=false; local i=1\n" +
                    " while i<=#recs do if recs[i] and recs[i].Name==" + Lua(p.ActorName) + " then recs[i].Type=\"Avatar\";recs[i].Parms=" + Lua("DNAFile=" + p.DnaPath + ";") + ";found=true end;i=i+1 end\n if not found then recs[#recs+1]={Name=" + Lua(p.ActorName) + ",Type=\"Avatar\",SubType=\"Infinity\",Parms=" + Lua("DNAFile=" + p.DnaPath + ";") + "} end\nend\n"
            );
            var files = new List<string> { "DNA|" + p.DnaPath[..^5], "Entity|" + p.ModelEntity };
            files.AddRange(Lines(p.PreloadFiles));
            if (p.ProgressionTree != "")
                files.Add("GameDB|gamedb/core/" +
            p.ProgressionTree + ".lua|1|progression");
            Text(
                mod,
                "skilltrees/DataMap.patch",
                "if DataMap and DataMap.Actor then\n DataMap.Actor[" + Lua(p.ActorName) + "]={Includes={" + string.Join(',',
                    Lines(p.PreloadIncludes).Select(Lua)) + "},Files={" + string.Join(',', files.Distinct().Select(Lua)) +
                    "}}\nend\n"
            );
            string dnaMember = assets.MemberName("characters/characters.zip", p.DnaPath);
            byte[] dna =
                NativeDnaEditor.Edit(assets.ReadMember("characters/characters.zip", p.DnaPath), Fields(p));
            DiPackageWriter.Patch(
                assets.Effective("characters/characters.zip"),
                new Dictionary<string, byte[]> { { dnaMember, dna } },
                Path.Combine(mod, "assets/characters/characters.zip")
            );
            // Always carry the selected icon's real descriptor + texture so export is independent of loose MTB support.
            string icon = Icon(p);
            byte[] descriptor, texture;
            string textureId;
            if (p.PortraitImageFile != "")
            {
                texture = CharacterAssets.PortraitDds(p.PortraitImageFile);
                textureId =
                Sha(texture)[..16];
                descriptor = CharacterAssets.Descriptor(icon, textureId);
            }
            else
            {
                byte[] originalDescriptor = assets.ReadMember("ui/icons/icons.zip", p.PortraitResource + ".mtb");
                textureId =
                CharacterAssets.TextureId(originalDescriptor);
                texture = assets.Texture(textureId);
                descriptor =
                CharacterAssets.AliasDescriptor(originalDescriptor, icon);
            }
            string member;
            try
            {
                member = assets.MemberName("ui/icons/icons.zip", icon + ".mtb");
            }
            catch (InvalidOperationException) { member = icon.ToLowerInvariant() + ".mtb"; }
            DiPackageWriter.Patch(
                assets.Effective("ui/icons/icons.zip"),
                new Dictionary<string, byte[]> { { member, descriptor } },
                Path.Combine(mod, "assets/ui/icons/icons.zip")
            );
            Put(mod, "assets/textures/" + textureId + ".tbody", texture);
            var patches = new List<StartupPatch>();
            if (Lines(p.AudioDependencies).Length > 0)
            {
                var targets = new List<string> { Path.Combine(assets.Game, "assets/sound/bankloads.bdp") };
                string mods =
                    Path.Combine(assets.Game, "mods");
                if (Directory.Exists(mods))
                    targets.AddRange(Directory.GetDirectories(mods).Where(d =>
                    !Path.GetFileName(d).StartsWith('.') && !Path.GetFileName(d).StartsWith('_')).SelectMany(d =>
                    new[]{Path.Combine(d,"assets/sound/bankloads.bdp"),Path.Combine(d,
                    "sound/bankloads.bdp")}).Where(File.Exists));
                int n = 0;
                foreach (string target in targets.Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    byte[] original = File.ReadAllBytes(target);
                    var doc =
                        XDocument.Parse(Encoding.UTF8.GetString(DiPackageWriter.Crypt(original)));
                    var banks =
                        doc.Root!.Elements("bank").Where(x => string.Equals((string?)x.Attribute("name"), p.LoadAudio +
                        ".bnk", StringComparison.OrdinalIgnoreCase)).ToArray();
                    if (banks.Length != 1)
                        throw new InvalidDataException("Audio bank dependency record missing or ambiguous: " + p.LoadAudio + " in " + target);
                    foreach (string dep in Lines(p.AudioDependencies))
                    if (!banks[0].Elements("loaditem").Any(x =>
                        x.Value.Equals(dep, StringComparison.OrdinalIgnoreCase)))
                        banks[0].Add(new XElement("loaditem",
                        dep));
                    byte[] patched =
                        DiPackageWriter.Crypt(Encoding.UTF8.GetBytes(doc.ToString(SaveOptions.DisableFormatting)));
                    string payload = "startup-patches/" + (n++) + ".bdp";
                    Put(stage, payload, patched);
                    patches.Add(new(Path.GetRelativePath(assets.Game, target).Replace('\\', '/'), payload, Sha(original),
                        Sha(patched)));
                }
            }
            var hashes = Directory.GetFiles(mod, "*", SearchOption.AllDirectories).ToDictionary(f =>
                Path.GetRelativePath(stage, f).Replace('\\', '/'), f => Sha(File.ReadAllBytes(f)));
            var sources = new[]{assets.Effective("characters/characters.zip"),
                assets.Effective("ui/icons/icons.zip")}.ToDictionary(f => Path.GetRelativePath(assets.Game,
                f).Replace('\\', '/'), f => Sha(File.ReadAllBytes(f)));
            Text(
                stage,
                "di-playbox-install.json",
                JsonSerializer.Serialize(new CharacterInstallPlan(1, folder, p.ModId, patches, hashes, sources),
                    CharacterProject.JsonOptions)
            );
            p.Save(Path.Combine(stage, "character-project.json"));
            Text(
                stage,
                "README.txt",
                "Install using DIPlaybox > Character mod builder > Install exported ZIP. Close the game first.\n" +
                    "This package was built for the selected game and active mods. Startup tables are hash-checked and backed up before installation.\n" + "The mod uses existing native models and animations; no new animation conversion is provided.\n" + string.Join("\n", notes) + "\n"
            );
            Text(
                stage,
                "validation.json",
                JsonSerializer.Serialize(
                    new
                    {
                        status = "structurally_checked",
                        gameplayTested = false,
                        actor = p.ActorName,
                        portrait = icon,
                        audio =
                        p.LoadAudio,
                        notes
                    },
                    CharacterProject.JsonOptions
                )
            );
            string full = Path.GetFullPath(outputZip);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            string temporary = full + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                ZipFile.CreateFromDirectory(stage, temporary, CompressionLevel.Optimal, false);
                File.Move(temporary, full,
                true);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
            return notes;
        }
        finally { Directory.Delete(stage, true); }
    }
}
