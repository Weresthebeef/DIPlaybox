using DIPlaybox.Core;
using System.Text;

static byte[] Chunk()
{
    using var ms = new MemoryStream();
    using var writer = new BinaryWriter(ms);
    writer.Write(new byte[] {0x1B, 0x4C, 0x75, 0x61, 0x51, 0, 1, 4, 4, 4, 8, 0});
    writer.Write(0); // main prototype source name
    writer.Write(0); writer.Write(0); // line defined, last line defined
    writer.Write((byte)0); writer.Write((byte)0); writer.Write((byte)2); writer.Write((byte)2);
    writer.Write(1); writer.Write((uint)0x0080001E); // one RETURN opcode
    writer.Write(2); // constants
    writer.Write((byte)4); writer.Write(4); writer.Write(Encoding.ASCII.GetBytes("abc")); writer.Write((byte)0);
    writer.Write((byte)4); writer.Write(4); writer.Write(Encoding.ASCII.GetBytes("def")); writer.Write((byte)0);
    writer.Write(0); // nested prototypes
    writer.Write(0); // line info
    writer.Write(0); // locals
    writer.Write(0); // upvalues
    return ms.ToArray();
}
void Test(bool pass, string message)
{
    if (!pass) throw new Exception("FAIL: " + message);
    Console.WriteLine("PASS: " + message);
}

byte[] sample = Convert.FromHexString("1E3650B0E1B48E466DD1DE6597AA59CA");
Test(GatewayDi2Codec.TryDecode(sample, out var value) && value != null, "DI2 AES record IV auto-detected");
Test(value!.Record == 1 && value.Type == 2 && value.Display == "keysum", "DI2 known Gateway key recovered");
Test(GatewayDi2Codec.Verify(sample, value), "DI2 original ciphertext reencrypts identically");
Test(GatewayDi2Codec.Encrypt(value, "keysum").AsSpan().SequenceEqual(sample), "DI2 no-change edit is identical");
Test(GatewayDi2Codec.TryDecode(GatewayDi2Codec.Encrypt(value, "newName"), out var changedValue)
    && changedValue!.Display == "newName", "DI2 edited value decodes correctly");


string discoveryRoot = Path.Combine(Path.GetTempPath(), "DIPlaybox-loc-test-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(discoveryRoot);
try
{
    string loose = Path.Combine(discoveryRoot, "names.txt");
    File.WriteAllText(loose, "IGP_CaptainAmerica=Captain America\n", System.Text.Encoding.UTF8);
    string packed = Path.Combine(discoveryRoot, "lang.zip");
    using (var zip = System.IO.Compression.ZipFile.Open(packed, System.IO.Compression.ZipArchiveMode.Create))
    {
        var member = zip.CreateEntry("english/strings.txt");
        using var stream = new StreamWriter(member.Open());
        stream.Write("IGP_Clu=Clu");
    }
    var matches = LocalizationDiscovery.Scan(discoveryRoot, new[] { "IGP_CaptainAmerica", "IGP_Clu" });
    Test(matches.Matches.Any(x => x.Key == "IGP_CaptainAmerica" && x.ArchiveMember == null), "finds loose-file localization key");
    Test(matches.Matches.Any(x => x.Key == "IGP_Clu" && x.ArchiveMember == "english/strings.txt"), "finds localization key inside ZIP");
    Test(matches.ArchivesExamined == 1, "counts scanned archives");
}
finally { Directory.Delete(discoveryRoot, recursive: true); }

byte[] original = Chunk();
var inspected = Lua51StringEditor.Inspect(original);
Test(inspected.Count == 2, "inspects Lua 5.1 strings");
Test(inspected[0].Preview == "abc" && inspected[1].Preview == "def", "recovers string constants");

var edits = new Dictionary<int, byte[]>
{
    [inspected[0].ConstantOffset] = Encoding.ASCII.GetBytes("LONGER STRING"),
    [inspected[1].ConstantOffset] = new byte[] { 0, 255, 22 }
};
byte[] patched = Lua51StringEditor.Replace(original, edits);
var changed = Lua51StringEditor.Inspect(patched);
Test(changed[0].Preview == "LONGER STRING", "replaces longer string");
Test(changed[1].Value.AsSpan().SequenceEqual(new byte[] { 0, 255, 22 }), "preserves binary string");
Test(original.AsSpan(0, 12).SequenceEqual(patched.AsSpan(0, 12)), "preserves Lua header");
Test(Lua51StringEditor.Replace(original, new Dictionary<int, byte[]>()).AsSpan().SequenceEqual(original), "no-op binary identity");
Test(!original.AsSpan().SequenceEqual(patched), "original source unchanged");
if (args.Length != 0)
{
    byte[] supplied = File.ReadAllBytes(args[0]);
    var strings = Lua51StringEditor.Inspect(supplied);
    Test(strings.Count > 0, "inspects supplied compiled gateway");
    int decodedCount = 0; var found = new Dictionary<int, GatewayDi2Codec.Value>();
    foreach (var e in strings)
        if (GatewayDi2Codec.TryDecode(e.Value, out var decoded) && decoded != null)
        {
            Test(GatewayDi2Codec.Verify(e.Value, decoded), "decoded Gateway constant roundtrip " + e.Index);
            found[e.ConstantOffset] = decoded;
            decodedCount++;
        }
    var records = GatewayDi2Registry.Extract(supplied, found);
    Test(records.Count > 0, "reconstructs Gateway records");
    var clu = records.SingleOrDefault(x => x.InternalName == "TRN_Clu");
    Test(clu != null, "finds Clu by native Lua table assignment");
    Test(clu!.Id == "1000152" && clu.DisplayName == "IGP_Clu" &&
        clu.Properties.GetValueOrDefault("sku") == "3", "Clu SKU and displayName associated correctly");
    Test(clu.DisplayNameConstantOffset != null, "Clu displayName linked to actual bytecode constant");
    var elsa = records.SingleOrDefault(x => x.InternalName == "FRO_Elsa");
    Test(elsa != null && elsa.DisplayName == "IGP_Elsa" &&
        elsa.Id == "1000025", "Elsa ID/displayName associated correctly");
    var baymax = records.SingleOrDefault(x => x.InternalName == "BHS_Baymax_MarkOne");
    Test(baymax != null && baymax.DisplayName == "IGP_Baymax" &&
        baymax.Id == "1000148", "Baymax ID/displayName associated correctly");

    Console.WriteLine($"Decoded {decodedCount} constants, reconstructed {records.Count} records.");
    Test(Lua51StringEditor.Replace(supplied, new Dictionary<int, byte[]>()).AsSpan().SequenceEqual(supplied),
        "preserves supplied gateway byte-for-byte without edits");
    Console.WriteLine($"Inspected supplied Gateway: {strings.Count} string constants");
}
