using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DIPlaybox.Core;

public enum NativeViewer
{
    None, Lua, Resource, Preview
}
public enum NativeEditor
{
    Inspector, Archive, Oct, Meridian, Tuple, Localization, Lua, Resource, Preview, Fsb, Audio,
    Table
}
public enum FormatWriteCapability
{
    None, ExportOnly, LimitedEdit
}
public enum FormatFamily
{
    Archive, Tuple, Dictionary, Database, Material, Texture, Geometry, Collision, Shader, Script,
    Audio, Save, Table
}
public enum FormatValidationStatus
{
    HeaderOnly, ExistingCodec, LocalArchiveRegression
}
public enum FormatConfidence
{
    Unknown, ExtensionHint, Signature, HeaderValidated
}
public enum FormatGame
{
    DI1, DI2, DI3
}
public enum FormatPlatform
{
    Pc, WiiU, PlayStation3, PlayStation4, Xbox360, XboxOne
}
public enum FormatByteOrder
{
    Unknown, LittleEndian, BigEndian, Mixed, NotApplicable
}

public sealed record FormatDescriptor(
    string Id, string Name, IReadOnlyList<string> Extensions, NativeViewer Viewer,
    string Reader, string Writer, string Validation, string Editor,
    IReadOnlyList<string> Companions, string Compatibility, string Reference,
    IReadOnlyList<FormatGame> GameCandidates, IReadOnlyList<FormatPlatform> PlatformCandidates,
    NativeEditor EditorKind, FormatWriteCapability WriteCapability,
    string Signatures, FormatFamily Family, IReadOnlyList<FormatByteOrder> ByteOrders,
    FormatValidationStatus ValidationStatus, IReadOnlyList<string> Contributors, string KnownLimitations);

public sealed record FormatMatch(
    FormatDescriptor? Format, FormatConfidence Confidence, FormatByteOrder ByteOrder,
    string Variant, string Evidence, string? Warning = null)
{
    public bool HasBinaryEvidence => Confidence >= FormatConfidence.Signature;
    // Empty candidates mean the platform or game cannot be inferred from available evidence.
    public IReadOnlyList<FormatGame> GameCandidates =>
        HasBinaryEvidence ? Format?.GameCandidates ?? Array.Empty<FormatGame>() : Array.Empty<FormatGame>();
    public IReadOnlyList<FormatPlatform> PlatformCandidates => Variant switch
    {
        "Recovered Wii U PSX AES" => Array.AsReadOnly(new[] { FormatPlatform.WiiU }),
        "GX2" => Array.AsReadOnly(new[] { FormatPlatform.WiiU }),
        "PC PSX AES" or "PC CMP1" => Array.AsReadOnly(new[] { FormatPlatform.Pc }),
        _ => HasBinaryEvidence ? Format?.PlatformCandidates ?? Array.Empty<FormatPlatform>() : Array.Empty<FormatPlatform>()
    };
}

/// <summary>Catalog and bounded, non-mutating header identification for native assets.
/// Header validation is only preliminary. Existing codecs must validate and authorize writes.
/// </summary>
public static class NativeFormatRegistry
{
    public const int ProbeBytes = 128;
    private const string ReferenceRoot =
        "https://github.com/Kokonotcu/DisneyInfinityTools/blob/772fc9f5380596bd32820fd613c54bc310b2c1ab/FORMATS.md";
    private static readonly IReadOnlyList<FormatDescriptor> formats = Array.AsReadOnly(new[]
    {
        Format(
            "zip",
            "Standard ZIP",
            ".zip",
            NativeViewer.None,
            "ArchiveService",
            "ZIP32 staged save copies and existing ZIP editing",
            "CRC/size and central/local integrity",
            "Native Archive Editor / Archive Manager",
            "",
            "DI1/DI2 PC observed; standard ZIP is not game-specific",
            "2-archives-zip"
        ),
        Format(
            "di-archive",
            "Disney Infinity indexed archive",
            ".zip",
            NativeViewer.None,
            "ArchiveService (three AES profiles)",
            "Native Archive Editor (validated ZIP32 profiles); existing default-key patch writer",
            "Index, local/central consistency, name hash, CRC/size, MD5",
            "Native Archive Editor",
            "",
            "DI3 PC default and PC alternate observed; console alternate recovered through RPCS3 and previously validated against two Wii U archives; plain index remains unvalidated",
            "2-archives-zip"
        ),
        Format(
            "tuple",
            "Native tuple container",
            "",
            NativeViewer.None,
            "NativeTupleDocument + existing specialized readers",
            "Fixed-width numeric/name-reference edits for validated named subtypes",
            "Shared bitfield, bounds, hierarchy, reference and count validation",
            "Universal Tuple Editor",
            ".oct .mer .bent .banm .bct",
            "DI1/DI2/DI3 PC little-endian specimens and two Wii U big-endian OCT specimens validated",
            "3-tuple-files-oct-mer-merdebug-bent-banm-bct"
        ),
        Format(
            "oct",
            "OCT scene / model",
            ".oct",
            NativeViewer.Preview,
            "NativeTupleDocument / OctDocument / PreviewApi",
            "Fixed-width numeric and existing name references",
            "Shared tuple validation / OCT preview",
            "Universal Tuple Editor / Experimental OCT Editor",
            ".mtb .vbuf .ibuf .bent .mer",
            "DI1/DI2/DI3 PC and two Wii U big-endian model specimens validated; subtype requires interpretation",
            "4-worlds-realms-exploders"
        ),
        Format(
            "mer",
            "Meridian graph",
            ".mer .merdebug .mtc",
            NativeViewer.None,
            "NativeTupleDocument / MeridianDocument (.mer)",
            "Fixed-width tuple edits; specialized .mer reference edits",
            "Shared tuple and specialized readback",
            "Universal Tuple Editor / Meridian Editor (.mer)",
            ".mer .merdebug .mtc .ap",
            "Original PC MER/MERDEBUG specimens validated; MTC and other companion subtypes require separate evidence",
            "5-meridian-graphs"
        ),
        Format(
            "bent",
            "BENT alias table",
            ".bent",
            NativeViewer.Resource,
            "NativeTupleDocument / BentDocument",
            "Fixed-width tuple numeric and existing name references",
            "Shared tuple validation; existing BENT viewer",
            "Universal Tuple Editor / BENT Viewer",
            ".banm .bct .oct",
            "Original DI3 PC Yoda and Hawkeye BENT specimens validated; other platform layouts require evidence",
            "3-tuple-files-oct-mer-merdebug-bent-banm-bct"
        ),
        Format(
            "animation",
            "Animation tuple",
            ".banm .bct",
            NativeViewer.None,
            "NativeTupleDocument",
            "Fixed-width tuple numeric and existing name references",
            "Shared tuple validation",
            "Universal Tuple Editor",
            ".bent .oct .banm .bct",
            "Original DI1/DI2/DI3 PC BCT and DI1 binary BANM specimens validated; text/non-tuple BANM is outside binary writing",
            "3-tuple-files-oct-mer-merdebug-bent-banm-bct"
        ),
        Format(
            "dct",
            "Localization dictionary",
            ".dct",
            NativeViewer.None,
            "NativeDictionaryDocument / Localization Browser",
            "Validated translation-value copy writer",
            "Hash probing / UTF-8 pool / exact reconstruction",
            "DCT Dictionary Editor / Localization Browser",
            "stringids*.dct",
            "DICT v0x2000 locally validated in DI1/DI2/DI3 PC archives; Xbox 360-labelled dictionaries share layout; legacy DI1 lang.zip variant excluded",
            "9-localisation-dct"
        ),
        Format(
            "chd",
            "Compiled game database",
            ".chd",
            NativeViewer.None,
            "Reference only",
            "Unavailable",
            "Header only",
            "Format Inspector",
            ".lua",
            "CHD v0x3000 DI3 PC reference",
            "101-chd-compiled-gamedb-tables"
        ),
        Format(
            "xldb",
            "XLDB binary database",
            ".xldb",
            NativeViewer.None,
            "Reference only",
            "Unavailable",
            "Signature only",
            "Format Inspector",
            "",
            "Reviewed local controls specimens; variant unresolved",
            ""
        ),
        Format(
            "mtb",
            "Material bundle",
            ".mtb",
            NativeViewer.Resource,
            "MaterialBundleReader",
            "Unavailable",
            "Bundle and shader-dependent reader",
            "BENT / MTB Viewer",
            ".shd .tbody .tstream .oct",
            "PC and Wii U profile-dependent",
            "6-materials-mtb-and-textures-tbody"
        ),
        Format(
            "texture",
            "Native texture body / stream",
            ".tbody .tstream",
            NativeViewer.Preview,
            "TextureDecoder / PreviewApi",
            "PNG export",
            "Supported texture decoding",
            "Texture / Model Viewer",
            ".tbody .tstream .mtb",
            "PC DDS and reviewed Wii U GX2",
            "63-textures-tbody"
        ),
        Format(
            "dds",
            "DDS texture",
            ".dds",
            NativeViewer.Preview,
            "TextureDecoder",
            "PNG export",
            "Supported DDS decoding",
            "Texture / Model Viewer",
            "",
            "Generic image container; game/platform indeterminate",
            ""
        ),
        Format(
            "gx2",
            "GX2 texture",
            "",
            NativeViewer.Preview,
            "TextureDecoder / Gx2ExternalPreview",
            "PNG export",
            "Supported GX2 decoding",
            "Texture / Model Viewer",
            ".tbody .tstream",
            "Wii U-style GX2; game indeterminate",
            ""
        ),
        Format(
            "png",
            "PNG image",
            ".png",
            NativeViewer.Preview,
            "TextureDecoder",
            "PNG export",
            "Image decoder",
            "Texture / Model Viewer",
            "",
            "Generic image container",
            ""
        ),
        Format(
            "geometry",
            "Vertex / index buffers",
            ".vbuf .ibuf .vtxf",
            NativeViewer.None,
            "NativeVertexData / PreviewApi via OCT",
            "Unavailable",
            "Companion-dependent preview",
            "Format Inspector",
            ".oct .mtb .vtxf .vbuf .ibuf",
            "PC/Wii U layouts differ; raw buffers lack unique magic",
            "7-shaders-and-vertex-formats"
        ),
        Format(
            "collision",
            "Collision data / block table",
            ".btd .btm",
            NativeViewer.None,
            "Reference only",
            "Unavailable",
            "Header only",
            "Format Inspector",
            ".btd .btm .oct",
            "DI1 and DI3 PC block-table signatures; variant-specific",
            "8-collision-btd-btm"
        ),
        Format(
            "shader",
            "Shader metadata / program",
            ".shd",
            NativeViewer.None,
            "PC/Wii U shader profiles (via MTB)",
            "Unavailable",
            "Profile-dependent",
            "Format Inspector",
            ".mtb .vtxf",
            "DI1/DI2/DI3 PC and Wii U differ",
            "7-shaders-and-vertex-formats"
        ),
        Format(
            "lua",
            "Lua source / bytecode / native script",
            ".lua .luac .dnax .sx",
            NativeViewer.Lua,
            "LuaDecoder / Gateway codecs",
            "Supported source and constant edits",
            "Lua 5.1 parser and targeted readback",
            "Lua Viewer / Gateway Editor",
            ".chd .dnax .sx",
            "Lua header determines byte order; version and platform need context",
            "11-lua-bytecode-and-expendables-packages"
        ),
        Format(
            "slng",
            "SLNG engine script",
            "",
            NativeViewer.Lua,
            "Lua Viewer identification",
            "Unavailable",
            "Signature only",
            "Lua Viewer",
            ".sx",
            "Reviewed native SX specimens; complete decoding pending",
            ""
        ),
        Format(
            "fsb",
            "FMOD sound bank",
            ".fsb",
            NativeViewer.None,
            "AudioAsset / FsbPcmBank",
            "FSB5 v1 PCM16/MPEG supported profiles",
            "Bank parser and supported rebuild",
            "FSB5 Sound Bank Editor",
            ".fev .fsb",
            "FSB3/4 identified only; FSB5 support codec/flags dependent",
            ""
        ),
        Format(
            "audio",
            "Native audio / dialogue container",
            ".wav .wem .bnk .dbnk .ogg .flac .fev .mp3",
            NativeViewer.None,
            "AudioAsset / AudioConvert",
            "Supported conversion/export only",
            "Codec-dependent",
            "Audio Converter",
            ".bnk .dbnk .wem .fsb .fev",
            "PC/console endian and codec profiles vary",
            ""
        ),
        Format(
            "save",
            "PC / console save container",
            "",
            NativeViewer.None,
            "Reference only",
            "Unavailable",
            "Header only",
            "Format Inspector",
            "slot header / screenshot",
            "DI3 PC CMP1 reference; console encrypted variants unresolved",
            "12-save-files"
        ),
        Format(
            "table",
            "Delimited text table",
            ".csv .tsv .psv",
            NativeViewer.None,
            "DelimitedTable",
            "Supported text editing",
            "DelimitedTable parser",
            "CommaBeef",
            "",
            "Generic text; extension hint",
            ""
        )
    });

    private static FormatDescriptor Format(string id, string name, string extensions, NativeViewer viewer,
        string reader, string writer, string validation, string editor, string companions, string compatibility,
            string reference) =>
        new(id, name, Array.AsReadOnly(extensions.Split(' ', StringSplitOptions.RemoveEmptyEntries)), viewer,
            reader, writer, validation, editor, Array.AsReadOnly(companions.Split(' ',
                StringSplitOptions.RemoveEmptyEntries)),
            compatibility, reference.Length == 0 ? "Local DIPlaybox research and Wiki" : ReferenceRoot + "#" +
                reference,
            Array.AsReadOnly(id switch
            {
                "chd" or "save" => new[] { FormatGame.DI3 },
                "tuple" => new[] { FormatGame.DI1, FormatGame.DI2, FormatGame.DI3 },
                "collision" => new[] { FormatGame.DI1, FormatGame.DI3 },
                "animation" or "oct" or "mer" => new[] { FormatGame.DI1, FormatGame.DI2, FormatGame.DI3 },
                "bent" => new[] { FormatGame.DI3 },
                "di-archive" or "dct" or "mtb" or "texture" or "geometry" or "shader" or "lua" or "fsb" or "audio" =>
                    new[] { FormatGame.DI1, FormatGame.DI2, FormatGame.DI3 },
                _ => Array.Empty<FormatGame>()
            }),
            Array.AsReadOnly(id switch
            {
                "chd" or "save" or "dct" or "collision" or "mer" or "bent" or "animation" =>
                    new[] { FormatPlatform.Pc },
                "tuple" or "oct" or "mtb" or "texture" or "geometry" or "shader" or "di-archive" =>
                    new[] { FormatPlatform.Pc, FormatPlatform.WiiU },
                "gx2" => new[] { FormatPlatform.WiiU },
                _ => Array.Empty<FormatPlatform>()
            }),
            id switch
            {
                "zip" or "di-archive" => NativeEditor.Archive,
                "tuple" or "oct" or "mer" or "bent" or "animation" => NativeEditor.Tuple,
                "dct" => NativeEditor.Localization,
                "lua" or "slng" => NativeEditor.Lua,
                "mtb" => NativeEditor.Resource,
                "texture" or "dds" or "gx2" or "png" => NativeEditor.Preview,
                "fsb" => NativeEditor.Fsb,
                "audio" => NativeEditor.Audio,
                "table" => NativeEditor.Table,
                _ => NativeEditor.Inspector
            },
            id switch
            {
                "zip" or "di-archive" or "tuple" or "oct" or "mer" or "bent" or "animation" or "dct" or "lua" or "fsb" or "table" => FormatWriteCapability.LimitedEdit,
                "texture" or "dds" or "gx2" or "png" or "audio" => FormatWriteCapability.ExportOnly,
                _ => FormatWriteCapability.None
            },
            id switch
            {
                "zip" => "PK 03 04 / PK 05 06 / PK 07 08",
                "di-archive" => "PK FF FF; encrypted PK-FFFF profiles",
                "tuple" or "oct" or "mer" or "bent" or "animation" =>
                    "0x45017629 (LE / BE tuple); subtype uses context",
                "dct" => "DICT",
                "chd" => "0x0123ABCD (LE)",
                "xldb" => "XLDB",
                "mtb" => "BNDL / LDNB",
                "texture" => "DDS / Gfx2 where present",
                "dds" => "DDS (with trailing space)",
                "gx2" => "Gfx2",
                "png" => "89 50 4E 47 0D 0A 1A 0A",
                "collision" => "0xC001D00D / 0xC007D00D (BTM)",
                "lua" => "1B 4C 75 61 (binary); source has no unique magic",
                "slng" => "SLNG",
                "fsb" => "FSB3 / FSB4 / FSB5",
                "audio" => "RIFF/RIFX WAVE, DBNK, BKHD, OggS, fLaC",
                "save" => "0x207 + CMP1 at 0x40 (PC candidate)",
                _ => "No validated unique signature; extension and companion context"
            },
            id switch
            {
                "zip" or "di-archive" => FormatFamily.Archive,
                "tuple" or "oct" or "mer" or "bent" or "animation" => FormatFamily.Tuple,
                "dct" => FormatFamily.Dictionary,
                "chd" or "xldb" => FormatFamily.Database,
                "mtb" => FormatFamily.Material,
                "texture" or "dds" or "gx2" or "png" => FormatFamily.Texture,
                "geometry" => FormatFamily.Geometry,
                "collision" => FormatFamily.Collision,
                "shader" => FormatFamily.Shader,
                "lua" or "slng" => FormatFamily.Script,
                "fsb" or "audio" => FormatFamily.Audio,
                "save" => FormatFamily.Save,
                _ => FormatFamily.Table
            },
            Array.AsReadOnly(id switch
            {
                "zip" or "di-archive" or "dct" or "chd" or "dds" or "fsb" or "save" or "collision" =>
                    new[] { FormatByteOrder.LittleEndian },
                "gx2" or "png" => new[] { FormatByteOrder.BigEndian },
                "tuple" or "oct" or "mer" or "bent" or "animation" or "mtb" or "texture" or "geometry" or "shader" or "lua" or "audio" =>
                    new[] { FormatByteOrder.LittleEndian, FormatByteOrder.BigEndian },
                _ => new[] { FormatByteOrder.Unknown }
            }),
            id switch
            {
                "zip" or "di-archive" => FormatValidationStatus.LocalArchiveRegression,
                "chd" or "xldb" or "collision" or "shader" or "save" or "slng" => FormatValidationStatus.HeaderOnly,
                _ => FormatValidationStatus.ExistingCodec
            },
            Array.AsReadOnly(id switch
            {
                "di-archive" => new[] {
                    "DIPlaybox project contributors",
                    "DI3Archives.cs author (unresolved)",
                    "Luigi Auriemma / QuickBMS and DI BMS contributors",
                    "Kokonotcu / Rüzgar Koray Genç",
                    "DI-Texture-Works and local RPCS3 key research contributors"
                },
                "tuple" or "oct" or "mer" or "bent" or "animation" => new[] {
                    "DIPlaybox project contributors",
                    "zzh8829 and JiroTheOne (tuple research)",
                    "Kokonotcu / Rüzgar Koray Genç"
                },
                "mtb" or "texture" or "geometry" or "shader" or "gx2" => new[] {
                    "DIPlaybox and DI-Texture-Works contributors",
                    "LucasLhomme / DisneyInfinityCreator contributors",
                    "AssetWiiUdio and OctaneCharacterViewer contributors",
                    "Kokonotcu / Rüzgar Koray Genç",
                    "AboodXD and Exzap (GX2 research)"
                },
                _ when reference.Length != 0 => new[] { "DIPlaybox project contributors",
                    "Kokonotcu / Rüzgar Koray Genç" },
                _ => new[] { "DIPlaybox project contributors" }
            }),
            id switch
            {
                "di-archive" =>
                    "Reading and staged copy writing support the three original-specimen-validated AES profiles for reviewed ZIP32 structures. Plain indexed archives, unsupported methods, ZIP64 and broader console coverage remain unresolved.",
                "tuple" or "oct" or "mer" or "bent" or "animation" =>
                    "Shared magic cannot conclusively identify the subtype or platform. Validated six named tuple formats allow fixed-width numeric and existing name-reference edits; unknown subtypes, opaque blobs, structural resizing and unvalidated variants remain read-only.",
                "dct" =>
                    "Canonical DICT v0x2000 only. Translation changes preserve hash slots and rebuild the UTF-8 pool; key addition, reseeding and container variants are unavailable.",
                "chd" or "xldb" or "collision" or "shader" or "save" =>
                    "Dedicated structured writer is unavailable; profile and semantic validation remain pending.",
                "texture" or "geometry" or "mtb" or "gx2" or "dds" =>
                    "Platform-specific companion layouts, codecs and shader profiles limit decoding; preview/export does not authorize native writing.",
                "fsb" =>
                    "Writing limited to supported FSB5 v1 PCM16/MPEG samples and flags; other codecs and FSB3/4 remain unavailable.",
                _ => "Capabilities apply to reviewed variants. A header match alone never authorizes writing."
            });

    public static IReadOnlyList<FormatDescriptor> Formats => formats;

    /// <summary>Portable encyclopedia catalog. Contains no local paths, keys or copyrighted sample bytes.</summary>
    public static string ExportJson()
    {
        var serializerOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        };
        serializerOptions.Converters.Add(new JsonStringEnumConverter());
        return JsonSerializer.Serialize(new
        {
            schemaVersion = 1,
            scope = "Disney Infinity native format identification and existing DIPlaybox capabilities",
            formats,
            archiveProfiles = new[]
            {
                new { profile = "StandardZip", signature = "504B0304", readSupported = true, copyWriterSupported = true,
                    limitations = "ZIP also accepts empty/split signatures; ordinary ZIP editing and validated ZIP32 staged copies are available." },
                new { profile = "StandardDi", signature = "149763EA", readSupported = true, copyWriterSupported = true,
                    limitations = "Existing patch-copy writer and dedicated staged ZIP32 archive editor." },
                new { profile = "PcAlternate", signature = "BD8374C0", readSupported = true, copyWriterSupported = true,
                    limitations = "Validated PC ZIP32 specimen; staged copies only after full validation." },
                new { profile = "ConsoleAlternate", signature = "1181FD42", readSupported = true, copyWriterSupported =
                    true, limitations = "Recovered via RPCS3 PS3 runtime; two Wii U archives and edited copies validated. Universal console compatibility unverified." },
                new { profile = "PlainIndexed", signature = "504BFFFF", readSupported = false, copyWriterSupported =
                    false, limitations = "Index signature recognized; member profile unresolved." }
            }
        }, serializerOptions);
    }

    public static FormatDescriptor? ByExtension(string name)
    {
        string extension = Path.GetExtension(name);
        return formats.FirstOrDefault(format => format.Extensions.Contains(extension,
            StringComparer.OrdinalIgnoreCase));
    }

    public static IReadOnlyList<FormatDescriptor> CandidatesByExtension(string name)
    {
        string extension = Path.GetExtension(name);
        return Array.AsReadOnly(formats.Where(format => format.Extensions.Contains(extension,
            StringComparer.OrdinalIgnoreCase)).ToArray());
    }

    private static FormatDescriptor ById(string id) => formats.First(format => format.Id == id);

    public static FormatMatch Probe(ReadOnlySpan<byte> header, long length, string name = "")
    {
        if (length < 0 || header.Length > length)
            throw new ArgumentOutOfRangeException(nameof(length));
        var hint = ByExtension(name);
        FormatMatch Found(
            string id,
            FormatByteOrder order,
            string variant,
            string evidence,
            bool valid = false,
            string? warning = null
        )
        {
            var format = ById(id);
            if (hint != null && !CompatibleHint(hint.Id, id))
                warning = string.Join(
                    " ",
                    new[] { warning, $"Extension suggests {hint.Name}; binary evidence takes precedence." }.Where(x =>
                        x != null)
                );
            return new(
                format,
                valid ? FormatConfidence.HeaderValidated : FormatConfidence.Signature,
                order,
                variant,
                evidence,
                warning
            );
        }

        var archiveProfile = ArchiveEncryption.Detect(header);
        switch (archiveProfile)
        {
            case ArchiveEncryptionProfile.StandardDi:
                return Found("di-archive", FormatByteOrder.LittleEndian, "Default AES", "Encrypted PK-FFFF magic",
                    warning: "The archive reader validates the decoded index and member headers.");
            case ArchiveEncryptionProfile.PcAlternate:
                return Found("di-archive", FormatByteOrder.LittleEndian, "PC PSX AES", "Encrypted PK-FFFF magic",
                    warning: "Alternate PC profile; copy writing available for structurally validated ZIP32 specimens.");
            case ArchiveEncryptionProfile.ConsoleAlternate:
                return Found("di-archive", FormatByteOrder.LittleEndian, "Recovered Wii U PSX AES",
                    "Encrypted PK-FFFF magic",
                    warning: "Recovered from PS3 runtime through RPCS3 and previously validated on two Wii U archives; console coverage remains limited; copy writing is restricted to structurally validated ZIP32 specimens.");
            case ArchiveEncryptionProfile.PlainIndexed:
                bool valid = header.Length >= 8 && 8L + 8L * U32(header, 4, false) <= length;
                return Found("di-archive", FormatByteOrder.LittleEndian, "Plain indexed", "PK-FFFF index", valid,
                    valid ? "Member encryption/profile still requires validation." : "Index header is truncated or exceeds file length.");
            case ArchiveEncryptionProfile.StandardZip:
                return Found("zip", FormatByteOrder.LittleEndian, "ZIP", "ZIP signature");
        }
        bool tupleBig = header.StartsWith(new byte[] { 0x45, 0x01, 0x76, 0x29 });
        if (tupleBig || header.StartsWith(new byte[] { 0x29, 0x76, 0x01, 0x45 }))
        {
            bool valid = header.Length >= 0x3C && U32(header, 4, tupleBig) == 0x3F8CCCCD &&
                U32(header, 8, tupleBig) == 0 && U32(header, 0x0C, tupleBig) >= 1 &&
                U32(header, 0x10, tupleBig) >= 4 && 0x3CL + U32(header, 0x0C, tupleBig) + U32(header, 0x10,
                    tupleBig) <= length;
            string id = hint?.Id is "oct" or "bent" or "mer" or "animation" ? hint.Id : "tuple";
            return Found(id, tupleBig ? FormatByteOrder.BigEndian : FormatByteOrder.LittleEndian,
                "Tuple family", "0x45017629 tuple signature; subtype follows matching extension/context", valid,
                valid ? (id == "tuple" ? "Tuple subtype is ambiguous; inspect before choosing a specialized codec." : null) : "Tuple version or declared sizes require investigation.");
        }
        if (header.StartsWith("DICT"u8))
        {
            bool valid = header.Length >= 32 && U32(header, 4, false) == 0x2000 &&
                U32(header, 16, false) > 0 && 32L + 12L * U32(header, 16, false) <= length;
            return Found("dct", FormatByteOrder.LittleEndian, "DICT", "Dictionary signature", valid,
                valid ? null : "Unknown or truncated dictionary header.");
        }
        if (header.StartsWith(new byte[] { 0xCD, 0xAB, 0x23, 0x01 }))
        {
            bool valid = header.Length >= 32 && U32(header, 4, false) == 0x3000 &&
                U32(header, 8, false) == 32 && (long)U32(header, 24, false) + U32(header, 28, false) == length;
            return Found("chd", FormatByteOrder.LittleEndian, "CHD version 0x3000 candidate", "0x0123ABCD signature",
                valid,
                valid ? null : "Unknown or inconsistent CHD header.");
        }
        if (header.StartsWith("XLDB"u8))
            return Found("xldb", FormatByteOrder.Unknown, "XLDB", "XLDB signature");
        if (header.StartsWith("BNDL"u8) || header.StartsWith("LDNB"u8))
        {
            bool big = header.StartsWith("LDNB"u8);
            bool valid = header.Length >= 16 && U32(header, 4, big) == 1 && U32(header, 8, big) == length;
            return Found("mtb", big ? FormatByteOrder.BigEndian : FormatByteOrder.LittleEndian, "BNDL", "Bundle magic",
                valid,
                valid ? null : "Bundle length needs codec validation.");
        }
        if (header.StartsWith("DDS "u8))
            return Found(
                "dds",
                FormatByteOrder.LittleEndian,
                "DDS",
                "DDS magic",
                header.Length >= 128 && U32(header, 4, false) == 124
            );
        if (header.StartsWith("Gfx2"u8))
            return Found("gx2", FormatByteOrder.BigEndian, "GX2", "Gfx2 magic");
        if (header.StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }))
            return Found("png", FormatByteOrder.BigEndian, "PNG", "PNG signature");
        if (header.StartsWith(new byte[] { 27, 76, 117, 97 }))
        {
            var order = header.Length >= 7 ? header[6] switch
            {
                0 => FormatByteOrder.BigEndian,
                1 =>
                FormatByteOrder.LittleEndian,
                _ => FormatByteOrder.Unknown
            } : FormatByteOrder.Unknown;
            bool valid = header.Length >= 12 && header[4] == 0x51 && header[5] == 0 && order != FormatByteOrder.Unknown;
            return Found("lua", order, header.Length > 4 ? $"Lua version 0x{header[4]:X2}" : "Lua bytecode",
                "Lua binary signature", valid,
                valid ? null : "Only reviewed Lua 5.1 variants are supported.");
        }
        if (header.StartsWith("SLNG"u8))
            return Found("slng", FormatByteOrder.Unknown, "SLNG",
            "Engine script signature");
        if (header.StartsWith("FSB5"u8) || header.StartsWith("FSB4"u8) || header.StartsWith("FSB3"u8))
        {
            bool fsb5 = header.StartsWith("FSB5"u8);
            bool valid = fsb5 && header.Length >= 60 && 60L + U32(header, 12, false) + U32(header, 16, false) +
                U32(header, 20, false) <= length;
            bool editable = valid && U32(header, 4, false) == 1 && U32(header, 24, false) is 2 or 11 && U32(header, 32,
                false) == 0;
            return Found("fsb", FormatByteOrder.LittleEndian, fsb5 ? "FSB5" : header[3] == (byte)'4' ? "FSB4" : "FSB3",
                "FMOD bank magic", valid,
                editable ? "Sample metadata must still pass the bank editor." : "Writing is unavailable or requires a supported codec/version/flags.");
        }
        if ((header.StartsWith("RIFF"u8) || header.StartsWith("RIFX"u8)) && header.Length >= 12 && header.Slice(8,
            4).SequenceEqual("WAVE"u8))
            return Found(
                "audio",
                header.StartsWith("RIFX"u8) ? FormatByteOrder.BigEndian : FormatByteOrder.LittleEndian,
                "WAVE / WEM",
                "RIFF/RIFX WAVE"
            );
        if (header.StartsWith("DBNK"u8))
            return Found(
            "audio",
            header.Length > 5 && header[5] == 1 ? FormatByteOrder.BigEndian : FormatByteOrder.Unknown,
            "DBNK",
            "Dialogue bank signature"
        );
        if (header.StartsWith("BKHD"u8))
            return Found("audio", FormatByteOrder.Unknown, "Wwise BNK", "BKHD signature");
        if (header.StartsWith("OggS"u8) || header.StartsWith("fLaC"u8))
            return Found("audio", FormatByteOrder.Unknown, header.StartsWith("OggS"u8) ? "Ogg" : "FLAC",
                "Audio signature");
        if (header.StartsWith(new byte[] { 0x0D, 0xD0, 0x01, 0xC0 }) || header.StartsWith(new byte[] { 0x0D, 0xD0, 0x07,
            0xC0 }))
            return Found(
                "collision",
                FormatByteOrder.LittleEndian,
                "BTM block table",
                "Versioned collision table magic",
                header.Length >= 8 && 8L + 8L * U32(header, 4, false) == length
            );
        if (header.Length >= 0x54 && U32(header, 0, false) == 0x207 && header.Slice(0x40, 4).SequenceEqual("CMP1"u8))
            return Found("save", FormatByteOrder.LittleEndian, "PC CMP1", "Save container and compression magic",
                U32(header, 4, false) == length && 0x54L + U32(header, 0x48, false) <= length);
        if (hint != null)
            return new(hint, FormatConfidence.ExtensionHint, FormatByteOrder.Unknown, "Unresolved",
                "Filename extension only",
                    "No recognized binary signature. The selected codec must validate the contents.");
        return new(
            null,
            FormatConfidence.Unknown,
            FormatByteOrder.Unknown,
            "Unknown",
            "No recognized signature or extension."
        );
    }

    private static bool CompatibleHint(string hint, string actual) =>
        hint == actual || (hint == "zip" && actual == "di-archive") ||
        (hint == "texture" && actual is "dds" or "gx2" or "png") ||
        (hint == "lua" && actual == "slng");

    private static uint U32(ReadOnlySpan<byte> header, int offset, bool big) =>
        big ? BinaryPrimitives.ReadUInt32BigEndian(header.Slice(offset, 4)) :
            BinaryPrimitives.ReadUInt32LittleEndian(header.Slice(offset, 4));
}


