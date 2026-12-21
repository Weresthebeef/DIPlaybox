using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using DIPlaybox.Core;

var results = new List<object>();
string temp = Path.Combine(Path.GetTempPath(), "DIPlaybox-C1-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(temp);
void Check(bool condition, string name)
{
    if (!condition)
        throw new Exception(name);
    results.Add(new
    {
        name,
        status = "passed"
    });
}

string Hash(string path)
{
    using var stream = File.OpenRead(path);
    return Convert.ToHexString(SHA256.HashData(stream));
}

void Reject(Action action, string name)
{
    try
    {
        action();
    }
    catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException or NotSupportedException or EndOfStreamException)
    {
        Check(true, name);
        return;
    }

    throw new Exception("Expected rejection: " + name);
}

byte[] replacement = new byte[4099];
new Random(123).NextBytes(replacement);
string replacementFile = Path.Combine(temp, "replacement.bin");
File.WriteAllBytes(replacementFile, replacement);
void Exercise(string name, string path, bool requireDct = false)
{
    string originalHash = Hash(path);
    using var doc = new NativeArchiveDocument(path);
    Check(doc.Validate().Valid, name + " central/index/member/MD5 validation");
    Check(doc.CanWrite, name + " tested structural profile writable");
    using var edit = new ArchiveEditSession(doc);
    string copy = Path.Combine(temp, name + "-unchanged.zip");
    Check(edit.SaveAs(copy).Validation.Valid && Hash(copy) == originalHash, name + " no-op identical");
    var files = edit.Entries.Where(e => !e.Name.EndsWith('/')).ToArray();
    var first = requireDct ? files.First(e => e.Name.EndsWith(".dct", StringComparison.OrdinalIgnoreCase) &&
        e.Original!.Item.PackedSize > 512) : files[0];
    var second = files.First(e => e.Id != first.Id);
    var third = files.First(e => e.Id != first.Id && e.Id != second.Id);
    var fourth = files.First(e => e.Id != first.Id && e.Id != second.Id && e.Id != third.Id);
    var untouched = files.First(e => e.Id != first.Id && e.Id != second.Id && e.Id != third.Id && e.Id != fourth.Id);
    byte[] before = doc.Raw(
        untouched.Original!.LocalOffset,
        checked((int)(untouched.Original.LocalEnd - untouched.Original.LocalOffset))
    );
    edit.Replace(first.Id, replacement);
    Check(edit.Dirty && edit.CanUndo, name + " staged replace");
    edit.Undo();
    Check(!edit.Dirty, name + " undo");
    edit.Redo();
    Check(
        edit.Dirty && edit.Read(edit.Entries.Single(e => e.Id == first.Id)).SequenceEqual(replacement),
        name + " redo"
    );
    string single = Path.Combine(temp, name + "-single.zip");
    edit.SaveAs(single);
    using (var read = new NativeArchiveDocument(single))
        Check(
            read.Read(read.Members.Single(m => m.Item.Name == first.Name)).SequenceEqual(replacement),
            name + " single replacement readback"
        );
    edit.Replace(second.Id, replacement.Reverse().ToArray());
    string renamed = "c1-test/renamed" + Path.GetExtension(third.Name);
    edit.Rename(third.Id, renamed);
    edit.Remove(fourth.Id);
    edit.Add("c1-test/added.bin", replacementFile);
    if (doc.Encrypted)
        edit.RebuildIndex();
    string target = Path.Combine(temp, name + "-edited.zip");
    File.WriteAllText(target, "previous destination");
    var saved = edit.SaveAs(target);
    Check(
        saved.Backup != null && File.ReadAllText(saved.Backup) == "previous destination",
        name + " atomic replacement backup recovery"
    );
    using (var read = new NativeArchiveDocument(target))
    {
        Check(read.Validate().Valid && read.Profile == doc.Profile, name + " rebuilt index and directory");
        Check(
            read.Read(read.Members.Single(m => m.Item.Name == first.Name)).SequenceEqual(replacement),
            name + " first replacement"
        );
        Check(
            read.Read(read.Members.Single(m =>
                m.Item.Name == second.Name)).SequenceEqual(replacement.Reverse().ToArray()),
            name + " second replacement"
        );
        var renamedMember = read.Members.Single(m => m.Item.Name == renamed);
        Check(read.Read(renamedMember).SequenceEqual(doc.Read(third.Original!)), name + " renamed content exact");
        Check(
            read.ReadPacked(renamedMember).SequenceEqual(doc.ReadPacked(third.Original!)),
            name + " rename preserves original compressed stream"
        );
        Check(!read.Members.Any(m => m.Item.Name == fourth.Name), name + " removed member");
        Check(
            read.Read(read.Members.Single(m => m.Item.Name == "c1-test/added.bin")).SequenceEqual(replacement),
            name + " added member"
        );
        var still = read.Members.Single(m => m.Item.Name == untouched.Name);
        Check(
            read.Raw(still.LocalOffset, checked((int)(still.LocalEnd - still.LocalOffset))).SequenceEqual(before),
            name + " unchanged local record byte exact"
        );
        var centralA = (byte[])still.CentralRecord.Clone();
        var centralB = (byte[])untouched.Original.CentralRecord.Clone();
        Array.Clear(centralA, 42, 4);
        Array.Clear(centralB, 42, 4);
        Check(centralA.SequenceEqual(centralB), name + " untouched central metadata exact except offset");
    }

    if (doc.Encrypted && requireDct)
    {
        var member = doc.Members.First(m => m.Md5 != null);
        string malformed = Path.Combine(temp, "bad-md5.zip");
        File.Copy(path, malformed);
        byte[] record = (byte[])member.CentralRecord.Clone();
        int tag = record.AsSpan(46 + NativeArchiveDocument.U16(record, 28), NativeArchiveDocument.U16(record,
            30)).IndexOf("MD5"u8);
        if (tag < 0)
            throw new Exception("Expected MD5 extra");
        record[46 + NativeArchiveDocument.U16(record, 28) + tag + 3] ^= 1;
        byte[] encrypted = ArchiveEncryption.Transform(record, doc.Profile, 22 +
            member.DirectoryOffset - doc.DirectoryOffset);
        using (var stream = File.Open(malformed, FileMode.Open, FileAccess.Write))
        {
            stream.Position = member.DirectoryOffset;
            stream.Write(encrypted);
        }

        using (var corrupt = new NativeArchiveDocument(malformed))
            Check(
                corrupt.Validate().Issues.Any(i => i.Code == "md5" || i.Code == "md5-extra"),
                "corrupt central MD5 rejected"
            );
        string badHash = Path.Combine(temp, "bad-hash.zip");
        File.Copy(path, badHash);
        byte[] hash = doc.Decode(doc.Raw(8, 4), 8);
        hash[0] ^= 1;
        using (var stream = File.Open(badHash, FileMode.Open, FileAccess.Write))
        {
            stream.Position = 8;
            stream.Write(ArchiveEncryption.Transform(hash, doc.Profile, 8));
        }

        using (var corrupt = new NativeArchiveDocument(badHash))
            Check(
                !corrupt.CanWrite && corrupt.StructureIssues.Any(i => i.Code == "name-hash"),
                "corrupt index name hash disables writing"
            );
    }

    edit.CancelAll();
    Check(!edit.Dirty && !edit.CanUndo && !edit.CanRedo, name + " cancel staged edits");
    Reject(() => edit.SaveAs(path), name + " source overwrite rejected");
    Check(Hash(path) == originalHash, name + " source SHA256 unchanged");
}

try
{
    string zip = Path.Combine(temp, "fixture.zip");
    using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        for (int i = 0; i < 6; i++)
        {
            using var stream = archive.CreateEntry($"folder/file{i}.bin",
                i % 2 == 0 ? CompressionLevel.NoCompression : CompressionLevel.Optimal).Open();
            stream.Write(replacement);
        }

    Exercise("synthetic-zip", zip);
    string duplicate = Path.Combine(temp, "duplicate.zip");
    using (var archive = ZipFile.Open(duplicate, ZipArchiveMode.Create))
    {
        archive.CreateEntry("same.txt");
        archive.CreateEntry("same.txt");
    }

    using (var doc = new NativeArchiveDocument(duplicate))
        Check(
            !doc.CanWrite && doc.StructureIssues.Any(i => i.Code == "duplicate-name"),
            "duplicate names disable writing"
        );
    Check(DiPackageWriter.HashBytes("foo"u8) == 0xF6A5C420u, "MurmurHash3 independent known vector");
    string invalid = Path.Combine(temp, "truncated.zip");
    File.WriteAllBytes(invalid, File.ReadAllBytes(zip)[..^8]);
    Reject(() =>
    {
        using var x = new NativeArchiveDocument(invalid);
    }, "truncated ZIP rejected");
    string unknown = Path.Combine(temp, "unknown");
    File.WriteAllBytes(unknown, new byte[32]);
    Reject(() =>
    {
        using var x = new NativeArchiveDocument(unknown);
    }, "unknown profile rejected");
    string large = Path.Combine(temp, "large.zip");
    using (var archive = ZipFile.Open(large, ZipArchiveMode.Create))
    using (var stream = archive.CreateEntry("large.bin", CompressionLevel.NoCompression).Open())
        for (int i = 0; i < 128; i++)
            stream.Write(new byte[1024 * 1024]);
    using (var doc = new NativeArchiveDocument(large))
    using (var edit = new ArchiveEditSession(doc))
    {
        string target = Path.Combine(temp, "large-copy.zip");
        Check(
            edit.SaveAs(target).Validation.Valid && Hash(target) == Hash(large),
            "128 MiB stored archive streamed no-op"
        );
    }

    int local = Array.IndexOf(args, "--local");
    if (local >= 0)
    {
        using var json = JsonDocument.Parse(File.ReadAllText(args[local + 1]));
        foreach (var s in json.RootElement.EnumerateArray())
            Exercise(
                s.GetProperty("name").GetString()!,
                s.GetProperty("path").GetString()!,
                s.TryGetProperty("requireDct", out var dct) && dct.GetBoolean()
            );
    }

    int jsonArg = Array.IndexOf(args, "--json");
    if (jsonArg >= 0)
        File.WriteAllText(
            args[jsonArg + 1],
            JsonSerializer.Serialize(
                new
                {
                    status = "passed",
                    checks = results.Count,
                    results
                },
                new JsonSerializerOptions { WriteIndented = true }
            )
        );
    Console.WriteLine($"Archive editing: {results.Count} checks passed.");
}
finally
{
    Directory.Delete(temp, true);
}
