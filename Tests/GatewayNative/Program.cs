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
    Test(Lua51StringEditor.Replace(supplied, new Dictionary<int, byte[]>()).AsSpan().SequenceEqual(supplied),
        "preserves supplied gateway byte-for-byte without edits");
    Console.WriteLine($"Inspected supplied Gateway: {strings.Count} string constants");
}
