using System.Buffers.Binary;
using DIPlaybox.Core;

int checks = 0;
void Check(bool condition, string message)
{
    if (!condition)
        throw new Exception(message);
    checks++;
}
FormatMatch Probe(byte[] bytes, string name = "", long? length = null) =>
    NativeFormatRegistry.Probe(bytes, length ?? bytes.Length, name);
void U32(byte[] bytes, int offset, uint value, bool big = false)
{
    if (big)
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(offset, 4), value);
    else
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(offset, 4), value);
}

foreach (var format in NativeFormatRegistry.Formats)
{
    foreach (var extension in format.Extensions)
        Check(NativeFormatRegistry.CandidatesByExtension("member" + extension.ToUpperInvariant()).Any(candidate => candidate.Id == format.Id), $"Extension: {extension}");
    Check(format.Reader.Length > 0 && format.Writer.Length > 0 && format.Reference.Length > 0 && format.Signatures.Length > 0, format.Id + " metadata");
}
Check(NativeFormatRegistry.Formats.Select(x => x.Id).Distinct().Count() == NativeFormatRegistry.Formats.Count, "Duplicate format IDs");
Check(Probe([], "unknown").Confidence == FormatConfidence.Unknown, "Unknown");
Check(Probe([1, 2, 3], "test.oct").Confidence == FormatConfidence.ExtensionHint, "Extension fallback");
Check(Probe([1], "test.lua").Format?.Viewer == NativeViewer.Lua, "Headerless script routing");
Check(Probe("DDS "u8.ToArray(), "incorrect.lua").Format?.Id == "dds", "Binary takes precedence");
Check(Probe("DDS "u8.ToArray(), "incorrect.lua").Warning!.Contains("Extension"), "Mismatch details");
Check(Probe("SLNG"u8.ToArray(), "file.sx").Format?.Viewer == NativeViewer.Lua, "Engine script routing");
Check(NativeFormatRegistry.ByExtension("test.oct")?.EditorKind == NativeEditor.Tuple, "OCT editor registration");
Check(NativeFormatRegistry.ByExtension("test.dct")?.WriteCapability == FormatWriteCapability.LimitedEdit, "Validated dictionary value writing");
Check(Probe("Gfx2"u8.ToArray(), "hash.tbody").PlatformCandidates.SequenceEqual(new[] { FormatPlatform.WiiU }), "GX2 platform");
Check(Probe("Gfx2"u8.ToArray()).GameCandidates.Count == 0, "GX2 game indeterminate");

foreach (var (magic, expected) in new[] { ("149763EA", "Default AES"), ("BD8374C0", "PC PSX AES"), ("1181FD42", "Recovered Wii U PSX AES") })
{
    var result = Probe(Convert.FromHexString(magic), "archive.zip");
    Check(result.Format?.Id == "di-archive" && result.Variant == expected && result.Confidence == FormatConfidence.Signature, expected);
}
var plain = new byte[16];
Convert.FromHexString("504BFFFF").CopyTo(plain, 0);
U32(plain, 4, 1);
Check(Probe(plain).Confidence == FormatConfidence.HeaderValidated, "Plain index");
U32(plain, 4, uint.MaxValue);
Check(Probe(plain).Confidence == FormatConfidence.Signature, "Oversized index");
Check(Probe(Convert.FromHexString("504B0304")).Format?.Id == "zip", "Standard ZIP");
Check(Probe(Convert.FromHexString("1181FD42")).PlatformCandidates.SequenceEqual(new[] { FormatPlatform.WiiU }), "Console alternate candidate limited to archive-validated platform");
Check(NativeFormatRegistry.CandidatesByExtension("test.zip").Count == 2, "ZIP extension ambiguity");

foreach (bool big in new[] { false, true })
{
    byte[] tuple = new byte[65];
    U32(tuple, 0, 0x45017629, big);
    U32(tuple, 4, 0x3f8ccccd, big);
    U32(tuple, 12, 1, big);
    U32(tuple, 16, 4, big);
    Check(Probe(tuple).Format?.Id == "tuple" && Probe(tuple).Warning != null, "Ambiguous tuple subtype");
    Check(Probe(tuple, "x.oct").Format?.Viewer == NativeViewer.Preview, "OCT subtype");
    Check(Probe(tuple, "x.bent").Format?.Viewer == NativeViewer.Resource, "BENT subtype");
    Check(Probe(tuple, "x.merdebug").Format?.Id == "mer", "MER debug subtype");
    Check(Probe(tuple, "x.bct").Format?.Id == "animation", "Animation subtype");
    Check(Probe(tuple).ByteOrder == (big ? FormatByteOrder.BigEndian : FormatByteOrder.LittleEndian), "Tuple endian");
    Check(Probe(tuple).Confidence == FormatConfidence.HeaderValidated, "Tuple sizes");
    U32(tuple, 16, uint.MaxValue, big);
    Check(Probe(tuple).Confidence != FormatConfidence.HeaderValidated, "Bad tuple size");
}
var dct = new byte[44];
"DICT"u8.CopyTo(dct);
U32(dct, 4, 0x2000);
U32(dct, 16, 1);
Check(Probe(dct, "unknown").Format?.Id == "dct" && Probe(dct).Confidence == FormatConfidence.HeaderValidated, "DCT");
U32(dct, 16, uint.MaxValue);
Check(Probe(dct).Confidence == FormatConfidence.Signature, "DCT overflow");
var chd = new byte[40];
U32(chd, 0, 0x0123abcd);
U32(chd, 4, 0x3000);
U32(chd, 8, 32);
U32(chd, 24, 32);
U32(chd, 28, 8);
Check(Probe(chd).Confidence == FormatConfidence.HeaderValidated, "CHD");
U32(chd, 28, uint.MaxValue);
Check(Probe(chd).Confidence == FormatConfidence.Signature, "CHD overflow");

var fsb = new byte[60];
"FSB5"u8.CopyTo(fsb);
U32(fsb, 4, 1);
U32(fsb, 24, 2);
Check(Probe(fsb).Confidence == FormatConfidence.HeaderValidated, "FSB5 profile");
U32(fsb, 24, 15);
Check(Probe(fsb).Warning!.Contains("unavailable"), "Unsupported codec warning");
Check(Probe("FSB4"u8.ToArray()).Variant == "FSB4", "FSB4 detected");
Check(Probe("RIFFxxxxAVI "u8.ToArray()).Format == null, "Do not classify AVI audio");
Check(Probe("RIFXxxxxWAVE"u8.ToArray()).ByteOrder == FormatByteOrder.BigEndian, "RIFX WAVE");
byte[] lua = [27, 76, 117, 97, 0x51, 0, 0, 4, 4, 4, 8, 0];
Check(Probe(lua).ByteOrder == FormatByteOrder.BigEndian, "Lua BE");
lua[6] = 1;
Check(Probe(lua).ByteOrder == FormatByteOrder.LittleEndian, "Lua LE");
lua[4] = 0x54;
Check(Probe(lua).Confidence == FormatConfidence.Signature, "Lua unsupported variant");
var btm = Convert.FromHexString("0DD007C000000000");
Check(Probe(btm).Format?.Id == "collision" && Probe(btm).Confidence == FormatConfidence.HeaderValidated, "BTM");
var save = new byte[0x54];
U32(save, 0, 0x207);
U32(save, 4, (uint)save.Length);
"CMP1"u8.CopyTo(save.AsSpan(0x40));
Check(Probe(save).Format?.Id == "save", "PC save header");

// Every truncation of each representative header must be safe, including length claims
// that exceed the supplied prefix. Probe does not invoke the native codecs.
foreach (var fixture in new[] { plain, dct, chd, fsb, lua, btm, save, "BNDL"u8.ToArray(), "DDS "u8.ToArray() })
    for (int n = 0; n <= fixture.Length; n++)
    {
        _ = NativeFormatRegistry.Probe(fixture.AsSpan(0, n), fixture.Length, "x.bin");
        checks++;
    }

using (var catalog = System.Text.Json.JsonDocument.Parse(NativeFormatRegistry.ExportJson()))
{
    Check(catalog.RootElement.GetProperty("formats").GetArrayLength() == NativeFormatRegistry.Formats.Count, "JSON registry completeness");
    Check(catalog.RootElement.GetProperty("archiveProfiles").GetArrayLength() == 5, "JSON archive profiles");
    Check(catalog.RootElement.GetProperty("archiveProfiles").EnumerateArray().Count(p => p.GetProperty("copyWriterSupported").GetBoolean()) == 4, "Validated archive writer profiles in catalog");
    Check(catalog.RootElement.GetProperty("formats").EnumerateArray().All(f => f.GetProperty("contributors").GetArrayLength() > 0 && f.GetProperty("knownLimitations").GetString()!.Length > 0), "JSON attribution and limitations");
}
int exportArg = Array.IndexOf(args, "--export");
if (exportArg >= 0)
{
    File.WriteAllText(args[exportArg + 1], NativeFormatRegistry.ExportJson());
    args = args.Where((_, index) => index != exportArg && index != exportArg + 1).ToArray();
}

foreach (string path in args)
{
    using var stream = File.OpenRead(path);
    byte[] header = new byte[(int)Math.Min(stream.Length, NativeFormatRegistry.ProbeBytes)];
    stream.ReadExactly(header);
    var result = Probe(header, path, stream.Length);
    Console.WriteLine($"{Path.GetFileName(path)}: {result.Format?.Id ?? "unknown"} / {result.Variant} / {result.Confidence}");
    Check(result.HasBinaryEvidence, $"Local sample {path}");
}
Console.WriteLine($"Native format registry: {checks} checks passed.");

