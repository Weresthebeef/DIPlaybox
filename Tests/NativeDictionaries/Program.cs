using System.Buffers.Binary;
using System.Text.Json;
using DIPlaybox.Core;

int checks = 0;
void Check(bool ok, string description)
{
    if (!ok)
        throw new Exception(description);
    checks++;
}

void Reject(Action act)
{
    try
    {
        act();
    }
    catch (InvalidDataException)
    {
        checks++;
        return;
    }

    throw new Exception("Expected malformed dictionary rejection");
}

byte[] Fixture()
{
    // Two keys (1 and 4) collide in a three-slot table; both initially share a value.
    byte[] b = new byte[73];
    "DICT"u8.CopyTo(b);
    void W(int pos, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(pos), value);
    W(4, 0x2000);
    W(8, 0x99fc0d82);
    W(12, 0x13);
    W(16, 3);
    W(20, 1);
    W(24, 43);
    W(44, 1);
    W(48, 20);
    W(56, 4);
    W(60, 8);
    // pool offset 68, empty then "abc".
    b[69] = 97;
    b[70] = 98;
    b[71] = 99;
    return b;
}

byte[] raw = Fixture();
var d = new NativeDictionaryDocument(raw);
Check(d.CanWrite && d.Entries.Count == 2, "canonical fixture");
Check(d.Export().SequenceEqual(raw), "exact unchanged");
d.SetValue(1, "日本語\nlonger");
Check(d.Dirty && d.Value(4) == "abc", "shared value independent");
var edited = new NativeDictionaryDocument(d.Export());
Check(edited.Value(1) == "日本語\nlonger" && edited.Value(4) == "abc", "UTF8 edit");
d.Undo();
Check(d.Export().SequenceEqual(raw), "undo");
d.Redo();
Check(d.Value(1).Contains("longer"), "redo");
d.Discard();
Check(!d.Dirty, "discard");
Reject(() => d.SetValue(1, "bad\0text"));
Reject(() => new NativeDictionaryDocument(raw[..^1]));
var malformed = (byte[])raw.Clone();
malformed[48] = 1;
Reject(() => new NativeDictionaryDocument(malformed));
malformed = (byte[])raw.Clone();
malformed[56] = 1;
Reject(() => new NativeDictionaryDocument(malformed));
malformed = (byte[])raw.Clone();
malformed[28] = 1;
Reject(() => new NativeDictionaryDocument(malformed));
Check(
    NativeDictionaryDocument.TryHashName("abc", 0x99fc0d82, out uint hash) && hash == 0x2c5d65ee,
    "upstream short hash vector"
);
Check(
    NativeDictionaryDocument.TryHashName("test_key_longer_than_twelve", 0x99fc0d82, out hash) && hash == 0x04ab58fe,
    "upstream long hash vector"
);
Check(
    NativeDictionaryDocument.TryHashName("mba_side_yondu_quest_01\u00a0", 0x99fc0d82, out hash) && hash == 0x052867b3,
    "upstream Latin-1 hash vector"
);
Check(
    NativeDictionaryDocument.TryHashName("A\u2026B", 0x99fc0d82, out hash) && hash == 0x17a60739,
    "upstream ellipsis normalization"
);
Check(!NativeDictionaryDocument.TryHashName("日本", 0, out _), "non-Latin-1 key rejected");
var outcomes = new List<object>();
int originals = 0, canonical = 0, names = 0, changed = 0, failed = 0, archiveFailures = 0;
if (args.Length > 0)
{
    if (args[0] == "--header")
    {
        using var archive = new ArchiveService(args[1]);
        var member = archive.Items.First(i => i.Name.EndsWith(".dct"));
        Console.WriteLine(Convert.ToHexString(archive.Read(member).AsSpan(0, 64)));
        return;
    }

    string root = args[0];
    foreach (int game in new[]
    {
        1,
        2,
        3
    }

    )
    {
        string lang = Path.Combine(root, $"Disney Infinity {game}.0", "assets", "lang");
        foreach (string zip in Directory.EnumerateFiles(lang, "*.zip", SearchOption.AllDirectories))
        {
            int parsed = 0, exact = 0, errors = 0, matchedNames = 0, edits = 0;
            try
            {
                using var archive = new ArchiveService(zip);
                var docs = new List<(string Name, NativeDictionaryDocument Doc)>();
                foreach (var item in archive.Items.Where(i => i.Name.EndsWith(".dct",
                    StringComparison.OrdinalIgnoreCase)))
                {
                    originals++;
                    try
                    {
                        byte[] bytes = archive.Read(item);
                        var doc = new NativeDictionaryDocument(bytes);
                        parsed++;
                        docs.Add((item.Name, doc));
                        if (!doc.CanWrite)
                        {
                            errors++;
                            continue;
                        }

                        Check(doc.Export().SequenceEqual(bytes), "original exact");
                        exact++;
                        if (doc.Entries.Count > 0)
                        {
                            var e = doc.Entries[0];
                            doc.SetValue(e.Hash, e.Value + " [DIPlaybox test]");
                            Check(
                                new NativeDictionaryDocument(doc.Export()).Value(e.Hash).EndsWith(" [DIPlaybox test]"),
                                "original edit readback"
                            );
                            edits++;
                            doc.Discard();
                        }
                    }
                    catch (Exception ex)
                    {
                        errors++;
                        Console.WriteLine($"DI{game} {item.Name}: {ex.Message}");
                    }
                }

                var ids = docs.Where(x => Path.GetFileName(x.Name).StartsWith("stringids",
                    StringComparison.OrdinalIgnoreCase)).Select(x => x.Doc).ToArray();
                foreach (var item in docs)
                    matchedNames += item.Doc.ResolveNames(ids).Count;
            }
            catch (Exception ex)
            {
                archiveFailures++;
                Console.WriteLine($"DI{game} {Path.GetFileName(zip)}: {ex.Message}");
            }

            canonical += exact;
            failed += errors;
            names += matchedNames;
            changed += edits;
            outcomes.Add(new
            {
                game,
                archive = Path.GetFileName(zip),
                parsed,
                exact,
                errors,
                matchedNames,
                edits
            });
            Console.WriteLine($"DI{game} {Path.GetFileName(zip)}: {parsed} parsed, {exact} exact, {errors} excluded, {matchedNames} named");
        }
    }
}

var report = new
{
    checks,
    originals,
    canonical,
    failed,
    archiveFailures,
    names,
    changed,
    outcomes
};
Console.WriteLine(JsonSerializer.Serialize(report));
if (args.Length > 1)
    File.WriteAllText(args[1], JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
