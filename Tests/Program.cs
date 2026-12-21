using System.IO.Compression;
using System.Text.Json;
using DIPlaybox.Core;

string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../Artifacts"));
Directory.CreateDirectory(root);
if (args.Contains("--ui-smoke"))
{
    var thread = new Thread(() =>
    {
        Application.EnableVisualStyles();
        using var form = new DIPlaybox.CharacterBuilderForm();
        form.ShowInTaskbar = false;
        form.StartPosition = FormStartPosition.Manual;
        form.Location = new System.Drawing.Point(-20000, -20000);
        form.Show();
        Application.DoEvents();
        form.PerformLayout();
        using var bitmap = new System.Drawing.Bitmap(form.Width, form.Height);
        form.DrawToBitmap(bitmap, new System.Drawing.Rectangle(0, 0, form.Width, form.Height));
        bitmap.Save(Path.Combine(root, "builder-ui.png"));
    });
    thread.SetApartmentState(ApartmentState.STA);
    thread.Start();
    thread.Join();
    Console.WriteLine("UI rendered");
    return;
}

if (args.Contains("--character-workspace-smoke"))
{
    var i = Array.IndexOf(args, "--character-workspace-smoke");
    CharacterWorkspaceSmoke.Run(args.Length > i + 1 ? args[i + 1] : null);
    return;
}

if (args.Contains("--dictionary-ui-smoke"))
{
    NativeDictionaryUiSmoke.Run();
    return;
}

if (args.Contains("--tuple-ui-smoke"))
{
    NativeTupleUiSmoke.Run();
    return;
}

if (args.Contains("--archive-ui-smoke"))
{
    ArchiveEditorUiSmoke.Run();
    return;
}

if (args.Contains("--format-ui-smoke"))
{
    NativeFormatUiSmoke.Run();
    return;
}

int gameArg = Array.IndexOf(args, "--game");
if (gameArg < 0 || gameArg + 1 >= args.Length)
    throw new ArgumentException("Usage: BuilderTests --game <PC game folder>. Tests write only under Artifacts and a disposable fixture.");
string game = Path.GetFullPath(args[gameArg + 1]);
void Check(bool yes, string message)
{
    if (!yes)
        throw new Exception(message);
    Console.WriteLine("PASS " + message);
}

void Reject(Action action, string message)
{
    try
    {
        action();
    }
    catch (Exception e)when (e is InvalidDataException or InvalidOperationException)
    {
        Console.WriteLine("PASS " + message + ": " + e.Message);
        return;
    }

    throw new Exception("Expected rejection: " + message);
}

var p = CharacterProject.Cars("luigi");
p.GameFolder = game;
p.Save(Path.Combine(root, "luigi-project.json"));
Check(
    CharacterProject.Load(Path.Combine(root, "luigi-project.json")).AudioDependencies == p.AudioDependencies,
    "project settings roundtrip"
);
var assets = new CharacterAssets(p);
var original = assets.ReadMember("characters/characters.zip", p.DnaPath);
var patched = NativeDnaEditor.Edit(
    original,
    new Dictionary<string, string> { { "LoadAudio", "Cars_McQueen" }, { "DialogID", "LU" }, { "iconName",
        "ui/icons/npc_mg_luigi" } }
);
File.WriteAllBytes(Path.Combine(root, "rewritten-luigi.dnax"), patched);
Check(LuaDecoder.Analyze(patched).Kind == "Decoded Lua 5.1 tables", "native DNA compiler static semantic readback");
Reject(
    () => NativeDnaEditor.Edit(original, new Dictionary<string, string> { { "MissingField", "x" } }),
    "missing DNA fields rejected"
);
p.ModId = "local.bad_id";
Reject(() => CharacterModBuilder.Validate(p), "invalid CrabeLoader mod ID rejected");
p.ModId = "local.zztest-luigi";
Reject(() => CharacterModInstaller.Within(root, "../escape"), "parent traversal rejected");
Reject(() => CharacterModInstaller.Within(root, "C:/escape"), "absolute destination rejected");
Check(CharacterModBuilder.Lua("a\"\n\\b") == "\"a\\\"\\n\\\\b\"", "Lua strings escaped");
var notes = CharacterModBuilder.Validate(p);
Check(notes.Count > 0, "Luigi preset resolves installed model, DNA, portrait and audio");
Check(
    CharacterModBuilder.Icon(p).StartsWith("hud_playericons_", StringComparison.OrdinalIgnoreCase),
    "NPC portraits receive a player HUD alias"
);
byte[] npc = assets.ReadMember("ui/icons/icons.zip", p.PortraitResource + ".mtb");
byte[] alias = CharacterAssets.AliasDescriptor(npc, CharacterModBuilder.Icon(p));
Check(
    CharacterAssets.TextureId(npc) == CharacterAssets.TextureId(alias),
    "HUD alias preserves original portrait texture"
);
string output = Path.Combine(root, "luigi-unlock.zip");
CharacterModBuilder.Export(p, output);
CharacterInstallPlan plan;
using (var z = ZipFile.OpenRead(output))
{
    using var sr = new StreamReader(z.GetEntry("di-playbox-install.json")!.Open());
    plan = JsonSerializer.Deserialize<CharacterInstallPlan>(sr.ReadToEnd())!;
    Check(plan.Files.Keys.Any(k => k.EndsWith("icons.zip")), "portraits packed into native icon archive");
    Check(plan.StartupPatches.Count >= 1, "startup dependency changes included in install plan");
}

string fixture = Path.Combine(root, "fake-game-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(fixture);
File.WriteAllText(Path.Combine(fixture, "DisneyInfinity3.exe"), "fixture only");
File.WriteAllText(Path.Combine(fixture, "CrabeLoader.asi"), "fixture only");
foreach (var file in plan.Sources.Keys.Concat(plan.StartupPatches.Select(x => x.Target)).Distinct())
{
    string dst = CharacterModInstaller.Within(fixture, file);
    Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
    File.Copy(CharacterModInstaller.Within(game, file), dst);
}

string firstSource = plan.Sources.Keys.First();
string sourcePath = CharacterModInstaller.Within(fixture, firstSource);
byte[] before = File.ReadAllBytes(sourcePath);
File.WriteAllText(sourcePath, "stale");
Reject(() => CharacterModInstaller.Install(output, fixture), "changed source archive blocked before install");
File.WriteAllBytes(sourcePath, before);
string backup = CharacterModInstaller.Install(output, fixture);
Check(File.Exists(Path.Combine(backup, "installation.json")), "fixture install creates backup receipt");
Check(File.Exists(Path.Combine(fixture, "mods", plan.Folder, "mod.json")), "fixture install activates packaged mod");
foreach (var patch in plan.StartupPatches)
    Check(
        CharacterModBuilder.Sha(File.ReadAllBytes(CharacterModInstaller.Within(fixture,
            patch.Target))) == patch.AfterSha256,
        "fixture startup payload readback " + patch.Target
    );
Reject(() => CharacterModInstaller.Install(output, fixture), "stale package cannot overwrite changed startup tables");
CharacterModInstaller.Restore(Path.Combine(backup, "installation.json"), fixture);
Check(
    !Directory.Exists(Path.Combine(fixture, "mods", plan.Folder)),
    "backup restore removes generated mod from active folder"
);
foreach (var patch in plan.StartupPatches)
    Check(
        CharacterModBuilder.Sha(File.ReadAllBytes(CharacterModInstaller.Within(fixture,
            patch.Target))) == patch.BeforeSha256,
        "restore recovers exact original startup table"
    );
var chick = CharacterProject.Cars("chickhicks");
chick.GameFolder = game;
chick.ModId = "local.zztest-chick";
Check(CharacterModBuilder.Validate(chick).Count > 0, "Chick Hicks preset resolves native assets");
var custom = CharacterProject.Cars("luigi");
custom.GameFolder = game;
custom.ModId = "local.zztest-custom";
custom.PortraitImageFile = Path.Combine(root, "custom-portrait.png");
using (var image = new System.Drawing.Bitmap(96, 128))
{
    using var graphics = System.Drawing.Graphics.FromImage(image);
    graphics.Clear(System.Drawing.Color.CornflowerBlue);
    image.Save(custom.PortraitImageFile);
}

Check(
    CharacterAssets.PortraitDds(custom.PortraitImageFile).Length == 128 + 128 * 128 * 4,
    "custom image converts to PC RGBA DDS"
);
CharacterModBuilder.Export(custom, Path.Combine(root, "custom-luigi-unlock.zip"));
Check(File.Exists(Path.Combine(root, "custom-luigi-unlock.zip")), "custom portrait exports with a new packed resource");
File.WriteAllText(
    Path.Combine(root, "test-result.json"),
    JsonSerializer.Serialize(
        new { status = "passed", gameplayTested = false, package = output, fixture, backup },
        CharacterProject.JsonOptions
    )
);
