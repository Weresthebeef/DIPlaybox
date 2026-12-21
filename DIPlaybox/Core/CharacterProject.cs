using System.ComponentModel;
using System.Text.Json;

namespace DIPlaybox.Core;

public sealed class CharacterProject
{
    [Category("1. Sources"),
        Description("Installed PC game folder containing DisneyInfinity3.exe and assets. Active mod archive overrides are respected.")]
    [DisplayName("Game folder")]
    public string GameFolder { get; set; } = "";

    [Category("1. Sources"),
        Description("Optional extracted assets folder used to resolve additional portrait textures and loose files.")]
    [DisplayName("Extracted assets folder")]
    public string ExtractedAssetsFolder { get; set; } = "";

    [Category("2. Identity"), Description("Lowercase reverse-domain ID. Letters, numbers, dots and hyphens only.")]
    [DisplayName("Mod ID")]
    public string ModId { get; set; } = "local.character-unlock";

    [Category("2. Identity")]
    [DisplayName("Mod name")]
    public string ModName { get; set; } = "Character Unlock";

    [Category("2. Identity")]
    public string Version { get; set; } = "1.0.0";

    [Category("2. Identity")]
    public string Author { get; set; } = "Local mod";

    [Category("2. Identity"), Description("Exact engine ActorList name, not the model name. For example av_luigi.")]
    [DisplayName("Engine actor name")]
    public string ActorName { get; set; } = "";

    [Category("2. Identity")]
    [DisplayName("Display name")]
    public string DisplayName { get; set; } = "";

    [Category("2. Identity"), Description("Optional unused numeric SKU. Leave blank for CrabeLoader allocation.")]
    [DisplayName("SKU override")]
    public string SkuId { get; set; } = "";

    [Category("2. Identity")]
    public string Metadata { get; set; } = "Disney,Franchise_CARS";

    [Category("2. Identity")]
    [DisplayName("Description key")]
    public string DescriptionKey { get; set; } = "";

    [Category("3. Native character"), Description("Existing PC definition inside characters.zip; no assets/ prefix.")]
    [DisplayName("Native DNA path")]
    public string DnaPath { get; set; } = "";

    [Category("3. Native character"),
        Description("Existing native model entity without extension, e.g. characters/cars_luigi/cars_luigi.")]
    [DisplayName("Model entity")]
    public string ModelEntity { get; set; } = "";

    [Category("3. Native character"),
        Description("Optional existing progression filename stem. Blank adds no skill tree.")]
    [DisplayName("Progression tree")]
    public string ProgressionTree { get; set; } = "";

    [Browsable(false)]
    public string PreloadIncludes { get; set; } = "";

    [Browsable(false)]
    public string PreloadFiles { get; set; } = "";

    [Category("4. Portrait"),
        Description("Existing icon resource name, without ui/icons/ or .mtb. Used if no image is selected.")]
    [DisplayName("Existing portrait resource")]
    public string PortraitResource { get; set; } = "HUD_PlayerIcons_Default";

    [Category("4. Portrait"),
        Description("Optional PNG/JPEG/BMP portrait. Export resizes to 128x128 and packs its descriptor into icons.zip.")]
    [DisplayName("Custom portrait image")]
    public string PortraitImageFile { get; set; } = "";

    [Category("5. Audio"),
        Description("Existing audio bank without .bnk, e.g. Cars_McQueen. Blank preserves the native definition.")]
    [DisplayName("Main audio bank")]
    public string LoadAudio { get; set; } = "";

    [Category("5. Audio"), Description("Native dialogue identity, e.g. LU or CH. Blank preserves the original.")]
    [DisplayName("Dialogue ID")]
    public string DialogueId { get; set; } = "";

    [Browsable(false)]
    public string AudioDependencies { get; set; } = "";

    public static CharacterProject Cars(string name) => new()
    {
        ModId = "local.unlock-" + name,
        ModName = name == "luigi" ? "Luigi Unlock" : "Chick Hicks Unlock",
        ActorName = "av_" + name,
        DisplayName = name == "luigi" ? "Luigi" : "Chick Hicks",
        DnaPath = "characters/cars_" + name + ".dnax",
        ModelEntity = "characters/cars_" + name + "/cars_" + name,
        LoadAudio = "Cars_McQueen",
        DialogueId = name == "luigi" ? "LU" : "CH",
        PortraitResource = "npc_mg_" + name,
        PreloadIncludes = "vehicle_avatarcar.auto|Include\ncarweaponincludes|Include",
        AudioDependencies = (name == "luigi" ? "Luigi.dbnk" : "ChickHicks.dbnk") +
            "\nCARS_TBScript.dlg\ncarbody.bnk\ncarbody__car_horns.bnk"
    };
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };
    public void Save(string path) => File.WriteAllText(path, JsonSerializer.Serialize(this, JsonOptions));
    public static CharacterProject Load(string path) =>
        JsonSerializer.Deserialize<CharacterProject>(File.ReadAllText(path)) ?? throw new InvalidDataException("Empty project.");
}
