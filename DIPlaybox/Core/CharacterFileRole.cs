namespace DIPlaybox.Core;

/// <summary>Character workspace presentation hints. File headers still determine actual editor dispatch.</summary>
public sealed record CharacterFileRole(string Category, string Purpose, string Editor)
{
    public static CharacterFileRole Describe(string path)
    {
        string normalized = path.Replace('\\', '/').ToLowerInvariant();
        string extension = Path.GetExtension(normalized);
        string name = Path.GetFileName(normalized);
        var format = NativeFormatRegistry.ByExtension(path);
        if (normalized.EndsWith('/'))
            return new("Other files", "Archive folder", "Folder");
        if (extension == ".dnax")
            return new("Identity & registration", "Native actor definition and routing", "Character DNA Editor");
        if (extension is ".lua" or ".luac" && (name.Contains("toolset") || name.StartsWith("in2_")))
            return new("Combat & progression", "Skill, tool or action configuration", "Lua Viewer");
        if (extension is ".lua" or ".luac")
            return new("Identity & registration", "Registration or gameplay script", "Lua Viewer");
        if (extension is ".bent" or ".banm" or ".bct")
            return new("Rig & animation", "Motion binding or animation tuple", "Universal Tuple Editor");
        if (extension == ".oct" && (normalized.Contains("/motions/") || normalized.StartsWith("motions/")))
            return new("Rig & animation", "Motion or animation clip", "Universal Tuple Editor");
        if (extension is ".animtreeoverrides" or ".animtreeproject" or ".bmx" or ".btx" or ".sx")
            return new("Rig & animation", "Animation or behavior routing", format?.EditorKind == NativeEditor.Lua ? "Lua Viewer" : "Format Inspector");
        if (extension == ".oct")
            return new("Model & appearance", "Model or scene tuple", "Universal Tuple Editor");
        if (extension == ".mtb")
            return new(normalized.Contains("/icons/") || normalized.StartsWith("ui/") ? "Interface & language" : "Model & appearance", "Material bundle / texture bindings", "BENT / MTB Viewer");
        if (extension is ".vbuf" or ".ibuf" or ".vtxf" or ".shd")
            return new("Model & appearance", "Geometry buffer or shader companion", "Format Inspector");
        if (format?.Family == FormatFamily.Texture)
            return new("Model & appearance", "Texture image or stream", "Texture / Model Viewer");
        if (extension is ".mer" or ".merdebug" or ".mtc")
            return new("Combat & progression", "Meridian graph or companion", "Universal Tuple Editor");
        if (extension == ".fsb")
            return new("Sound & voice", "FMOD sample bank", "FSB5 Sound Bank Editor");
        if (extension == ".fev")
            return new("Sound & voice", "FMOD event project", "Format Inspector");
        if (extension is ".dlg" or ".name")
            return new("Sound & voice", "Dialogue routing or sample names", "Format Inspector");
        if (format?.Family == FormatFamily.Audio)
            return new("Sound & voice", "Audio project, bank or individual stream", "Audio Converter");
        if (extension == ".dct")
            return new("Interface & language", "Localized dictionary", "DCT Dictionary Editor");
        if (format?.Family == FormatFamily.Table)
            return new("Interface & language", "Delimited data table", "CommaBeef");
        if (normalized.StartsWith("ui/") || normalized.Contains("/ui/"))
            return new("Interface & language", "UI resource", format?.Editor ?? "Format Inspector");
        return new("Other files", format?.Name ?? "Unclassified companion", format?.Editor ?? "Format Inspector");
    }
}
