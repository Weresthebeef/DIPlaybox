using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DIPlaybox.Core;

var results = new List<object>();
var specimens = new List<object>();
int originalParsed = 0, originalEditable = 0;
var observedTypes = new HashSet<int>();
var observedExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
var oracleSamples = new List<object>();
int oracleArg = Array.IndexOf(args, "--oracle-dir");
string? oracleDir = oracleArg >= 0 ? args[oracleArg + 1] : null;
if (oracleDir != null)
    Directory.CreateDirectory(oracleDir);
void Check(bool condition, string name)
{
    if (!condition)
        throw new InvalidOperationException(name);
    results.Add(new
    {
        name,
        status = "passed"
    });
}

void Reject(Action action, string name)
{
    try
    {
        action();
    }
    catch (Exception ex) when (ex is InvalidDataException or FormatException or InvalidOperationException or ArgumentException)
    {
        Check(true, name);
        return;
    }

    throw new InvalidOperationException("Expected rejection: " + name);
}

byte[] Pack(uint value, int width, bool big)
{
    var bytes = new byte[width];
    for (int i = 0; i < width; i++)
        bytes[big ? width - 1 - i : i] = (byte)(value >> (8 * i));
    return bytes;
}

byte[] Make(bool big, bool zeroCount = false)
{
    byte[] names = Encoding.Latin1.GetBytes("\0RootPool\0Key\0Number\0Float\0Refs\0Blob\0Café\0Other\0");
    using var records = new MemoryStream();
    void Record(int depth, int type, int name, params byte[][] payload)
    {
        records.Write(Pack((uint)((depth << 10) | type), 2, big));
        records.Write(Pack((uint)name, 2, big));
        foreach (var bytes in payload)
            records.Write(bytes);
    }

    Record(1, 1, 1);
    Record(2, 0x11B, 3, Pack(0xFFFE, 2, big)); // signed -2
    Record(2, 0x17, 4, Pack(2, 2, big), Pack(0x80000000, 4, big)); // keyed float negative zero
    Record(2, 0x4A, 5, Pack(2, 2, big), Pack(7, 2, big), Pack(8, 2, big));
    Record(2, 0x27, 6, Pack(2, 2, big), Pack(3, 1, big), [0xAB, 0xCD, 0xEF]);
    Record(2, 0x35E, 3, Pack(2, 2, big), Pack(2, 2, big), Pack(uint.MaxValue, 4, big), Pack(0x80000000, 4, big));
    Record(2, 0x92, 4, Pack(2, 3, big), Pack(0x7FC01234, 4, big), Pack(0x3F800000, 4, big));
    Record(2, 0x0F, 5, Pack(2, 2, big), Pack(7, 2, big));
    Record(2, 5, 5, Pack(2, 2, big));
    byte[] header = new byte[60];
    Pack(0x45017629, 4, big).CopyTo(header, 0);
    Pack(0x3F8CCCCD, 4, big).CopyTo(header, 4);
    Pack((uint)names.Length, 4, big).CopyTo(header, 12);
    Pack((uint)records.Length, 4, big).CopyTo(header, 16);
    Pack(zeroCount ? 0u : 9u, 4, big).CopyTo(header, 20);
    header[31] = 0xA6; // opaque header byte must survive any edit
    return [.. header, .. names, .. records.ToArray()];
}

foreach (bool big in new[]
{
    false,
    true
}

)
{
    string label = big ? "BE" : "LE";
    byte[] input = Make(big);
    var document = new NativeTupleDocument(input);
    Check(
        document.CanWrite && document.BigEndian == big && document.Records.Count == 9,
        label + " full shared bitfield parse"
    );
    Check(document.Names[7] == "Café" && document.NameEntries[7].ByteLength == 5, label + " raw Latin-1 name table");
    Check(
        document.Records[1].ParentIndex == 0 && document.Records[1].Pool == "RootPool",
        label + " hierarchy and pool"
    );
    Check(document.Values(document.Records[1]) == "-2", label + " signed int16");
    Check(document.Values(document.Records[5]) == "-1, -2147483648", label + " signed int32 keyed list");
    Check(document.KeyIndex(document.Records[2]) == 2, label + " keyed float");
    Check(
        document.Values(document.Records[4]) == "ABCDEF" && !document.CanEditValues(document.Records[4]),
        label + " opaque keyed blob"
    );
    Check(document.Export().SequenceEqual(input), label + " untouched exact");
    foreach (var record in document.Records.Where(document.CanEditValues))
        Check(
            !document.SetValues(record, document.Values(record, forEdit: true)),
            label + $" no-op values 0x{record.Type:X}"
        );
    var scalar = document.Records[1];
    Check(document.SetValues(scalar, "0xABCD"), label + " fixed-width hex integer");
    byte[] edited = document.Export();
    Check(
        edited.AsSpan(0, scalar.ValueOffset).SequenceEqual(input.AsSpan(0, scalar.ValueOffset)) &&
            edited.AsSpan(scalar.ValueOffset + 2).SequenceEqual(input.AsSpan(scalar.ValueOffset + 2)),
        label + " unknown/unmodified bytes preserved"
    );
    var reparsed = new NativeTupleDocument(edited);
    Check(reparsed.Values(reparsed.Records[1]) == "-21555", label + " edit readback");
    document.Undo();
    Check(document.Export().SequenceEqual(input), label + " undo exact");
    document.Redo();
    Check(document.Export().SequenceEqual(edited), label + " redo exact");
    Reject(() => document.SetValues(scalar, "65536"), label + " width overflow");
    Reject(() => document.SetValues(scalar, "1, 2"), label + " fixed array size");
    Check(document.SetValues(document.Records[3], "8, 7"), label + " existing name-reference edit");
    Reject(() => document.SetValues(document.Records[3], "100, 7"), label + " invalid name reference");
    Check(document.SetKey(document.Records[8], 8), label + " keyed node reference edit");
    Reject(() => document.SetKey(document.Records[8], 100), label + " invalid key");
    document.Discard();
    Check(document.Export().SequenceEqual(input) && !document.CanUndo, label + " discard exact");
    var sentinel = new NativeTupleDocument(Make(big, true));
    Check(
        sentinel.CanWrite && sentinel.DeclaredRecordCount == 0 && sentinel.Export().SequenceEqual(Make(big, true)),
        label + " zero count sentinel"
    );
    byte[] mismatch = (byte[])input.Clone();
    Pack(100, 4, big).CopyTo(mismatch, 20);
    Check(!new NativeTupleDocument(mismatch).CanWrite, label + " record count mismatch disables writing");
    byte[] unknown = (byte[])input.Clone();
    int pos = document.Records[2].Offset;
    Pack(0, 2, big).CopyTo(unknown, pos);
    var incomplete = new NativeTupleDocument(unknown);
    Check(
        !incomplete.CanWrite && incomplete.ParsedEnd == pos && incomplete.ReadRange(0,
            unknown.Length).SequenceEqual(unknown),
        label + " unknown record preserves remainder"
    );
    Reject(() => incomplete.Export(), label + " unknown type write refused");
    byte[] badRef = (byte[])input.Clone();
    Pack(ushort.MaxValue, 2, big).CopyTo(badRef, document.Records[3].ValueOffset);
    Check(!new NativeTupleDocument(badRef).CanWrite, label + " invalid reference disables writing");
    byte[] badCount = (byte[])input.Clone();
    Pack(ushort.MaxValue, 2, big).CopyTo(badCount, document.Records[3].CountOffset);
    Check(!new NativeTupleDocument(badCount).CanWrite, label + " enormous array rejected");
    Reject(() => new NativeTupleDocument(input[..^1]), label + " truncated declared section rejected");
    Check(!new NativeTupleDocument([.. input, 0xCC]).CanWrite, label + " undeclared trailing bytes retained read-only");
}

Reject(() => new NativeTupleDocument(new byte[60]), "unrecognized signature rejected");
// Optional original archive list. Only read decoded members, never modify sources.
int local = Array.IndexOf(args, "--local");
if (local >= 0)
{
    using var manifest = JsonDocument.Parse(File.ReadAllText(args[local + 1]));
    foreach (var sample in manifest.RootElement.EnumerateArray())
    {
        string game = sample.GetProperty("game").GetString()!;
        string path = sample.GetProperty("path").GetString()!;
        using var archive = new ArchiveService(path);
        int parsed = 0, writable = 0;
        var candidates = archive.Items.Where(i =>
            Path.GetExtension(i.Name).ToLowerInvariant() is ".oct" or ".mer" or ".merdebug" or ".bent" or ".banm" or ".bct").GroupBy(i => Path.GetExtension(i.Name).ToLowerInvariant()).SelectMany(g => g.Take(12));
        foreach (var item in candidates)
        {
            if (item.Size > NativeTupleDocument.MaxBytes || item.Size < 4)
                continue;
            byte[] input = archive.Read(item);
            if (!input.AsSpan(0, 4).SequenceEqual(new byte[] { 0x29, 0x76, 1, 0x45 }) && !input.AsSpan(0,
                4).SequenceEqual(new byte[] { 0x45, 1, 0x76, 0x29 }))
            {
                specimens.Add(new
                {
                    game,
                    member = item.Name,
                    status = "non-tuple signature"
                });
                continue;
            }

            try
            {
                var document = new NativeTupleDocument(input);
                parsed++;
                originalParsed++;
                foreach (var record in document.Records)
                    observedTypes.Add(record.Type);
                observedExtensions.Add(Path.GetExtension(item.Name));
                if (!document.CanWrite)
                {
                    specimens.Add(new
                    {
                        game,
                        member = item.Name,
                        status = "read-only",
                        endian =
                        document.BigEndian ? "BE" : "LE",
                        issues = document.Issues.Take(4).ToArray()
                    });
                    continue;
                }

                writable++;
                originalEditable++;
                if (oracleDir != null && !document.BigEndian)
                {
                    string sampleName = $"sample-{oracleSamples.Count:D4}.bin";
                    File.WriteAllBytes(Path.Combine(oracleDir, sampleName), input);
                    oracleSamples.Add(new
                    {
                        file = sampleName,
                        records = document.Records.Count
                    });
                }

                Check(document.Export().SequenceEqual(input), game + " byte-exact " + item.Name);
                var recordToEdit = document.Records.FirstOrDefault(r => document.CanEditValues(r) &&
                    r.Layout.Kind == TupleValueKind.Integer && r.Count == 1);
                if (recordToEdit != null)
                {
                    string originalValue = document.Values(recordToEdit, true);
                    Check(!document.SetValues(recordToEdit, originalValue), game + " unchanged scalar " + item.Name);
                    Check(
                        document.SetValues(recordToEdit, originalValue == "0" ? "1" : "0"),
                        game + " fixed scalar edit " + item.Name
                    );
                    byte[] edited = document.Export();
                    Check(
                        edited.Length == input.Length && edited.AsSpan(0,
                            recordToEdit.ValueOffset).SequenceEqual(input.AsSpan(0, recordToEdit.ValueOffset)) &&
                            edited.AsSpan(recordToEdit.ValueOffset +
                            recordToEdit.Layout.ElementWidth).SequenceEqual(input.AsSpan(recordToEdit.ValueOffset +
                            recordToEdit.Layout.ElementWidth)),
                        game + " preserve other bytes " + item.Name
                    );
                    document.Undo();
                    Check(document.Export().SequenceEqual(input), game + " scalar undo " + item.Name);
                }

                specimens.Add(new
                {
                    game,
                    member = item.Name,
                    status = "exact",
                    endian =
                    document.BigEndian ? "BE" : "LE",
                    records = document.Records.Count,
                    sha256 =
                    Convert.ToHexString(SHA256.HashData(input))
                });
            }
            catch (InvalidDataException ex)
            {
                specimens.Add(new
                {
                    game,
                    member = item.Name,
                    status = "unsupported",
                    issue = ex.Message
                });
            }
        }

        Console.WriteLine($"{game} / {Path.GetFileName(path)}: {parsed} tuples parsed, {writable} exact writable.");
    }
}

if (oracleDir != null)
    File.WriteAllText(Path.Combine(oracleDir, "manifest.json"), JsonSerializer.Serialize(oracleSamples));
int jsonArg = Array.IndexOf(args, "--json");
if (jsonArg >= 0)
    File.WriteAllText(
        args[jsonArg + 1],
        JsonSerializer.Serialize(
            new
            {
                status = "passed",
                checks = results.Count,
                originalParsed,
                originalEditable,
                observedTypes =
                observedTypes.Order().Select(t => $"0x{t:X3}"),
                observedExtensions = observedExtensions.Order(),
                specimens,
                results
            },
            new JsonSerializerOptions { WriteIndented = true }
        )
    );
Console.WriteLine($"Native tuple codec: {results.Count} checks passed; {originalEditable}/{originalParsed} original tuples fully validated.");
