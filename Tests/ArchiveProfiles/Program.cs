using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DIPlaybox.Core;

var results = new List<object>();
var options = new JsonSerializerOptions
{
    WriteIndented = true
};
string scratch = Path.Combine(Path.GetTempPath(), "DIPlaybox-archive-test-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(scratch);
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
    catch (Exception ex) when (ex is InvalidDataException or EndOfStreamException or NotSupportedException)
    {
        Check(true, name);
        return;
    }

    throw new InvalidOperationException("Expected rejection: " + name);
}

string Digest(string path)
{
    using var stream = File.OpenRead(path);
    return Convert.ToHexString(SHA256.HashData(stream));
}

byte[] data = new byte[4097];
new Random(12345).NextBytes(data);
var keys = new[]
{
    (ArchiveEncryptionProfile.StandardDi, "681BBEEA63160188F9B7945104A51499", "149763EA"),
    (ArchiveEncryptionProfile.PcAlternate, "7DDD6D92F3A46ABAF061EBC3C01D7D88", "BD8374C0"),
    (ArchiveEncryptionProfile.ConsoleAlternate, "3E9FB2A6BE59CCCBD904BEEFFFE118FB", "1181FD42")
};
try
{
    foreach (var (profile, key, expected) in keys)
    {
        string label = profile.ToString();
        Check(
            Convert.ToHexString(Oracle([0x50, 0x4B, 0xFF, 0xFF], key)) == expected,
            label + " independently verified AES magic"
        );
        // Deliberately give the archive a hashed Wii U-style filename with no extension.
        string path = Path.Combine(scratch, expected + "0001");
        var entries = new[]
        {
            ("data.bin", false),
            ("compressed.bin", true),
            ("lang/strings.DCT", false),
            ("lang/packed.dct", true)
        };
        byte[] fixture = Fixture(entries, data, key);
        File.WriteAllBytes(path, fixture);
        using (var archive = new ArchiveService(path))
        {
            Check(
                archive.EncryptionProfile == profile && archive.Items.Count == 4,
                label + " hashed filename signature detection"
            );
            foreach (var item in archive.Items)
                Check(archive.Read(item).SequenceEqual(data), label + " " + item.Name + " CRC/size/readback");
            string extracted = Path.Combine(scratch, label);
            archive.Extract(archive.Items, extracted);
            Check(
                File.ReadAllBytes(Path.Combine(extracted, "lang", "packed.dct")).SequenceEqual(data),
                label + " extracted archive member"
            );
        }

        var truncated = fixture[..^12];
        string broken = Path.Combine(scratch, label + "-broken");
        File.WriteAllBytes(broken, truncated);
        Reject(() =>
        {
            using var archive = new ArchiveService(broken);
        }, label + " truncated member rejected");
        File.WriteAllBytes(broken, fixture[..7]);
        Reject(() =>
        {
            using var archive = new ArchiveService(broken);
        }, label + " truncated index rejected");
        var badIndex = (byte[])fixture.Clone();
        byte[] decoded = Oracle(badIndex[..40], key);
        BinaryPrimitives.WriteUInt32LittleEndian(decoded.AsSpan(12), 0);
        Oracle(decoded, key).CopyTo(badIndex, 0);
        File.WriteAllBytes(broken, badIndex);
        Reject(() =>
        {
            using var archive = new ArchiveService(broken);
        }, label + " overlapping index rejected");
        var badKey = (byte[])fixture.Clone();
        string wrongKey = keys.First(x => x.Item1 != profile).Item2;
        Oracle(Oracle(badKey[..40], key), wrongKey).CopyTo(badKey, 0);
        File.WriteAllBytes(broken, badKey);
        Reject(() =>
        {
            using var archive = new ArchiveService(broken);
        }, label + " wrong index/member key rejected");
        var badCrc = (byte[])fixture.Clone();
        // First member is stored, with an unencrypted tail after its encrypted 512 bytes.
        badCrc[40 + 30 + "data.bin".Length + 5 + 600] ^= 1;
        File.WriteAllBytes(broken, badCrc);
        Reject(() =>
        {
            using var archive = new ArchiveService(broken);
            archive.Read(archive.Items.First());
        }, label + " corrupted stored payload CRC rejected");
    }

    string zipPath = Path.Combine(scratch, "normal.zip");
    using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
    {
        using (var entry = zip.CreateEntry("stored.bin", CompressionLevel.NoCompression).Open())
            entry.Write(data);
        using (var entry = zip.CreateEntry("sub/compressed.bin", CompressionLevel.Optimal).Open())
            entry.Write(data);
    }

    using (var archive = new ArchiveService(zipPath))
    {
        Check(archive.EncryptionProfile == ArchiveEncryptionProfile.StandardZip, "Standard ZIP signature");
        foreach (var item in archive.Items)
            Check(archive.Read(item).SequenceEqual(data), "Standard ZIP " + item.Name);
        archive.Extract(archive.Items, Path.Combine(scratch, "zip-extracted"));
        Check(
            File.ReadAllBytes(Path.Combine(scratch, "zip-extracted", "sub", "compressed.bin")).SequenceEqual(data),
            "Standard ZIP extraction"
        );
    }

    byte[] zipBytes = File.ReadAllBytes(zipPath);
    int payloadAt = 30 + BinaryPrimitives.ReadUInt16LittleEndian(zipBytes.AsSpan(26)) +
        BinaryPrimitives.ReadUInt16LittleEndian(zipBytes.AsSpan(28));
    zipBytes[payloadAt + 10] ^= 1;
    string damagedZip = Path.Combine(scratch, "damaged.zip");
    File.WriteAllBytes(damagedZip, zipBytes);
    Reject(() =>
    {
        using var a = new ArchiveService(damagedZip);
        a.Read(a.Items[0]);
    }, "Standard ZIP CRC corruption rejected");
    // Optional local specimen manifest. The original files are opened only for reading.
    int manifestArg = Array.IndexOf(args, "--local");
    if (manifestArg >= 0)
    {
        using var manifest = JsonDocument.Parse(File.ReadAllText(args[manifestArg + 1]));
        foreach (var sample in manifest.RootElement.EnumerateArray())
        {
            string path = sample.GetProperty("path").GetString()!;
            string name = sample.GetProperty("name").GetString()!;
            var expected = Enum.Parse<ArchiveEncryptionProfile>(sample.GetProperty("profile").GetString()!);
            string before = Digest(path);
            int dctCount = 0;
            byte[]? patchData = null;
            string? patchName = null;
            using (var archive = new ArchiveService(path))
            {
                Check(archive.EncryptionProfile == expected, name + " detected original profile");
                foreach (var item in archive.Items.Where(i => !i.Name.EndsWith('/')))
                {
                    byte[] decoded = archive.Read(item);
                    if (sample.TryGetProperty("members", out var members) && members.TryGetProperty(item.Name,
                        out var hash))
                        Check(
                            Convert.ToHexString(SHA256.HashData(decoded)).Equals(hash.GetString(),
                                StringComparison.OrdinalIgnoreCase),
                            name + " recorded member SHA256 " + item.Name
                        );
                    else
                        Check(decoded.LongLength == item.Size, name + " member CRC/size " + item.Name);
                    if (item.Name.EndsWith(".dct", StringComparison.OrdinalIgnoreCase) && item.PackedSize > 512)
                    {
                        dctCount++;
                        patchData ??= decoded;
                        patchName ??= item.Name;
                    }
                }
            }

            if (sample.TryGetProperty("requireDct", out var requireDct) && requireDct.GetBoolean())
                Check(dctCount > 0, name + " fully encrypted original DCT >512 bytes");
            if (sample.TryGetProperty("testWriter", out var writer) && writer.GetBoolean())
            {
                string copy = Path.Combine(scratch, name + "-copy.zip");
                DiPackageWriter.Patch(path, new Dictionary<string, byte[]>(), copy);
                Check(Digest(copy) == before, name + " unchanged archive byte-exact");
                if (patchName != null)
                {
                    DiPackageWriter.Patch(path, new Dictionary<string, byte[]> { [patchName] = patchData! }, copy);
                    using var reopened = new ArchiveService(copy);
                    Check(
                        reopened.Read(reopened.Items.Single(i => i.Name == patchName)).SequenceEqual(patchData!),
                        name + " DCT writer copy readback"
                    );
                }
            }

            if (expected == ArchiveEncryptionProfile.ConsoleAlternate)
            {
                string hashed = Path.Combine(scratch, before[..16].ToLowerInvariant());
                File.Copy(path, hashed);
                using var renamed = new ArchiveService(hashed);
                Check(
                    renamed.EncryptionProfile == expected && renamed.Items.All(i =>
                        renamed.Read(i).LongLength == i.Size),
                    name + " original specimen copied to extensionless hashed filename"
                );
            }

            Check(Digest(path) == before, name + " original SHA256 unchanged");
        }
    }

    int jsonArg = Array.IndexOf(args, "--json");
    if (jsonArg >= 0)
        File.WriteAllText(
            args[jsonArg + 1],
            JsonSerializer.Serialize(new
            {
                status = "passed",
                checks = results.Count,
                results
            }, options)
        );
    Console.WriteLine($"Archive profile regression: {results.Count} checks passed.");
}
finally
{
    // scratch is a dedicated GUID directory created above for synthetic/output files only.
    Directory.Delete(scratch, recursive: true);
}

// Independent AES oracle: compute each block using the numeric block index,
// never calling the production CTR routine.
static byte[] Oracle(byte[] input, string key)
{
    using var aes = Aes.Create();
    aes.Key = Convert.FromHexString(key);
    byte[] result = new byte[input.Length];
    for (int start = 0; start < input.Length; start += 16)
    {
        byte[] counter = new byte[16];
        BinaryPrimitives.WriteUInt64BigEndian(counter.AsSpan(8), (ulong)(start / 16));
        byte[] block = aes.EncryptEcb(counter, PaddingMode.None);
        for (int i = 0; i < Math.Min(16, input.Length - start); i++)
            result[start + i] = (byte)(input[start + i] ^ block[i]);
    }

    return result;
}

static uint Crc(byte[] data)
{
    uint crc = uint.MaxValue;
    foreach (byte value in data)
    {
        crc ^= value;
        for (int bit = 0; bit < 8; bit++)
            crc = (crc >> 1) ^ ((crc & 1) != 0 ? 0xEDB88320u : 0);
    }

    return ~crc;
}

static byte[] Fixture((string Name, bool Compressed)[] members, byte[] data, string key)
{
    using var output = new MemoryStream();
    output.SetLength(8 + members.Length * 8);
    output.Position = output.Length;
    var offsets = new List<uint>();
    foreach (var (name, compressed) in members)
    {
        offsets.Add((uint)output.Position);
        byte[] packed = data;
        if (compressed)
        {
            using var stream = new MemoryStream();
            using (var deflate = new DeflateStream(stream, CompressionLevel.Optimal, true))
                deflate.Write(data);
            packed = stream.ToArray();
        }

        using var metadata = new MemoryStream();
        using (var w = new BinaryWriter(metadata, Encoding.UTF8, true))
        {
            byte[] nameBytes = Encoding.ASCII.GetBytes(name);
            w.Write(0x04034B50u);
            w.Write((ushort)20);
            w.Write((ushort)0);
            w.Write((ushort)(compressed ? 8 : 0));
            w.Write(0u);
            w.Write(Crc(data));
            w.Write((uint)packed.Length);
            w.Write((uint)data.Length);
            w.Write((ushort)nameBytes.Length);
            w.Write((ushort)5);
            w.Write(nameBytes);
            w.Write(new byte[] { 0x99, 0x99, 1, 0, 0x55 });
        }

        int encrypted = name.EndsWith(".dct", StringComparison.OrdinalIgnoreCase) ? packed.Length : Math.Min(512,
            packed.Length);
        output.Write(Oracle(metadata.ToArray().Concat(packed[..encrypted]).ToArray(), key));
        output.Write(packed.AsSpan(encrypted));
    }

    using var index = new MemoryStream();
    using (var w = new BinaryWriter(index, Encoding.UTF8, true))
    {
        w.Write(0xFFFF4B50u);
        w.Write((uint)members.Length);
        for (int i = 0; i < offsets.Count; i++)
        {
            w.Write((uint)i);
            w.Write(offsets[i]);
        }
    }

    output.Position = 0;
    output.Write(Oracle(index.ToArray(), key));
    return output.ToArray();
}
