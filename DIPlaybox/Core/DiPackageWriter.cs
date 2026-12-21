using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace DIPlaybox.Core;
// Creates a mod-owned archive copy. Unchanged encrypted local records stay byte-exact.
public static class DiPackageWriter
{
    public static byte[] Crypt(byte[] input, int skip = 0) => ArchiveEncryption.Transform(input,
        ArchiveEncryptionProfile.StandardDi, skip);
    private static uint Hash(string name) => HashBytes(Encoding.Latin1.GetBytes(name));
    public static uint HashBytes(ReadOnlySpan<byte> bytes)
    {
        uint h = 0;
        int p = 0;
        static uint Rot(uint x, int n) => (x << n) | (x >> (32 - n));
        unchecked
        {
            while (p + 4 <= bytes.Length)
            {
                uint k = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(bytes[p..]);
                p += 4;
                k *= 0xcc9e2d51;
                k = Rot(k, 15);
                k *= 0x1b873593;
                h ^= k;
                h = Rot(h, 13);
                h = h * 5 + 0xe6546b64;
            }

            uint tail = 0;
            for (int i = 0; p + i < bytes.Length; i++)
                tail |= (uint)bytes[p + i] << (8 * i);
            if (p < bytes.Length)
            {
                tail *= 0xcc9e2d51;
                tail = Rot(tail, 15);
                tail *= 0x1b873593;
                h ^= tail;
            }

            h ^= (uint)bytes.Length;
            h ^= h >> 16;
            h *= 0x85ebca6b;
            h ^= h >> 13;
            h *= 0xc2b2ae35;
            h ^= h >> 16;
            return h;
        }
    }

    private static uint Crc(byte[] data) => ArchiveService.Crc32(data);
    private sealed record Record(string Name, uint Offset, byte[] Central);
    public static void Patch(string source, IReadOnlyDictionary<string, byte[]> edits, string destination)
    {
        byte[] raw = File.ReadAllBytes(source);
        if (raw.Length < 30)
            throw new InvalidDataException("Truncated DI archive.");
        if (ArchiveEncryption.Detect(raw) != ArchiveEncryptionProfile.StandardDi)
            throw new NotSupportedException("The existing patch writer supports only the standard DI profile.");
        if (Path.GetFullPath(source).Equals(Path.GetFullPath(destination), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Choose a separate destination for the archive copy.");
        byte[] end = Crypt(raw[^22..]);
        if (BitConverter.ToUInt32(end) != 0x06054b50 || BitConverter.ToUInt16(end, 20) != 0)
            throw new InvalidDataException("Unsupported DI archive footer.");
        int count = BitConverter.ToUInt16(end, 10), centralAt = checked((int)BitConverter.ToUInt32(end, 16)),
            centralSize = checked((int)BitConverter.ToUInt32(end, 12));
        if (centralAt + centralSize != raw.Length - 22)
            throw new InvalidDataException("Invalid central directory.");
        byte[] head = Crypt(raw[..(8 + count * 8)]), central = Crypt(raw.AsSpan(centralAt, centralSize).ToArray(), 22);
        if (BitConverter.ToUInt32(head) != 0xffff4b50 || BitConverter.ToUInt32(head, 4) != count)
            throw new InvalidDataException("Unsupported DI index.");
        var hashes = new Dictionary<uint, uint>();
        for (int i = 0; i < count; i++)
            hashes.Add(BitConverter.ToUInt32(head, 12 + i * 8), BitConverter.ToUInt32(head, 8 + i * 8));
        var records = new List<Record>();
        int at = 0;
        while (at < central.Length)
        {
            if (BitConverter.ToUInt32(central, at) != 0x02014b50)
                throw new InvalidDataException("Invalid central record.");
            int n = BitConverter.ToUInt16(central, at + 28), e = BitConverter.ToUInt16(central, at + 30), c =
                BitConverter.ToUInt16(central, at + 32), size = 46 + n + e + c;
            string name = Encoding.Latin1.GetString(central, at + 46, n);
            uint offset = BitConverter.ToUInt32(central, at + 42);
            if (!hashes.TryGetValue(offset, out uint hash) || hash != Hash(name))
                throw new InvalidDataException("Archive lookup hash mismatch: " + name);
            records.Add(new(name, offset, central.AsSpan(at, size).ToArray()));
            at += size;
        }

        if (records.Count != count)
            throw new InvalidDataException("Archive count mismatch.");
        if (edits.Count == 0)
        {
            using var original = new ArchiveService(source);
            if (original.Items.Count != count)
                throw new InvalidDataException("Source count mismatch.");
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(destination))!);
            File.WriteAllBytes(destination, raw);
            return;
        }

        var changes = new Dictionary<string, byte[]>(edits, StringComparer.OrdinalIgnoreCase);
        if (changes.Keys.Any(n => n.Contains('\\') || n.Contains("..") || n.StartsWith('/') || n.Contains(':')))
            throw new InvalidDataException("Unsafe member name.");
        var existing = records.Select(r => r.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        int finalCount = count + changes.Keys.Count(n => !existing.Contains(n));
        if (finalCount > ushort.MaxValue)
            throw new InvalidDataException("Too many archive entries.");
        using var output = new MemoryStream();
        output.SetLength(8 + finalCount * 8);
        output.Position = output.Length;
        var next = new List<Record>();
        var sorted = records.OrderBy(r => r.Offset).ToArray();
        for (int i = 0; i < sorted.Length; i++)
        {
            var record = sorted[i];
            uint offset = checked((uint)output.Position);
            if (changes.TryGetValue(record.Name, out var data))
            {
                next.Add(WriteMember(output, record.Name, data));
                changes.Remove(record.Name);
            }
            else
            {
                int stop = i + 1 < sorted.Length ? (int)sorted[i + 1].Offset : centralAt;
                output.Write(raw, (int)record.Offset, stop - (int)record.Offset);
                byte[] row = (byte[])record.Central.Clone();
                BitConverter.GetBytes(offset).CopyTo(row, 42);
                next.Add(new(record.Name, offset, row));
            }
        }

        foreach (var edit in changes)
            next.Add(WriteMember(output, edit.Key, edit.Value));
        int nextCentral = checked((int)output.Position);
        byte[] directory = next.SelectMany(r => r.Central).ToArray();
        output.Write(Crypt(directory, 22));
        BitConverter.GetBytes((ushort)finalCount).CopyTo(end, 8);
        BitConverter.GetBytes((ushort)finalCount).CopyTo(end, 10);
        BitConverter.GetBytes((uint)directory.Length).CopyTo(end, 12);
        BitConverter.GetBytes((uint)nextCentral).CopyTo(end, 16);
        output.Write(Crypt(end));
        using var index = new MemoryStream();
        using (var writer = new BinaryWriter(index, Encoding.UTF8, true))
        {
            writer.Write(0xffff4b50u);
            writer.Write((uint)finalCount);
            var entries = next.Select(r => (Hash: Hash(r.Name), r.Offset)).OrderBy(r => r.Hash).ToArray();
            if (entries.Select(r => r.Hash).Distinct().Count() != entries.Length)
                throw new InvalidDataException("Member hash collision.");
            foreach (var r in entries)
            {
                writer.Write(r.Hash);
                writer.Write(r.Offset);
            }
        }

        output.Position = 0;
        output.Write(Crypt(index.ToArray()));
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        File.WriteAllBytes(destination, output.ToArray());
        using var verify = new ArchiveService(destination);
        if (verify.Items.Count != finalCount)
            throw new InvalidDataException("Output count mismatch.");
        foreach (var edit in edits)
        {
            var entry = verify.Items.Single(x => x.Name.Equals(edit.Key, StringComparison.OrdinalIgnoreCase));
            if (!verify.Read(entry).AsSpan().SequenceEqual(edit.Value))
                throw new InvalidDataException("Output readback failed: " + edit.Key);
        }
    }

    private static Record WriteMember(Stream output, string name, byte[] data)
    {
        if (name.Any(c => c > 255))
            throw new InvalidDataException("DI member names must be Latin-1.");
        byte[] text = Encoding.Latin1.GetBytes(name);
        uint crc = Crc(data), offset = checked((uint)output.Position);
        byte[] packed;
        using (var ms = new MemoryStream())
        {
            using (var deflate = new DeflateStream(ms, CompressionLevel.Optimal, true))
                deflate.Write(data);
            packed = ms.ToArray();
        }

        using var local = new MemoryStream();
        using (var w = new BinaryWriter(local, Encoding.UTF8, true))
        {
            w.Write(0x04034b50u);
            w.Write((ushort)20);
            w.Write((ushort)0);
            w.Write((ushort)8);
            w.Write(0u);
            w.Write(crc);
            w.Write((uint)packed.Length);
            w.Write((uint)data.Length);
            w.Write((ushort)text.Length);
            w.Write((ushort)0);
            w.Write(text);
        }

        int prefix = ArchiveEncryption.EncryptedPayloadLength(name, packed.Length);
        output.Write(Crypt(local.ToArray().Concat(packed[..prefix]).ToArray()));
        output.Write(packed.AsSpan(prefix));
        byte[] extra = Encoding.ASCII.GetBytes("KF\x13\0MD5").Concat(MD5.HashData(data)).ToArray();
        using var central = new MemoryStream();
        using (var w = new BinaryWriter(central, Encoding.UTF8, true))
        {
            w.Write(0x02014b50u);
            w.Write((ushort)20);
            w.Write((ushort)20);
            w.Write((ushort)0);
            w.Write((ushort)8);
            w.Write(0u);
            w.Write(crc);
            w.Write((uint)packed.Length);
            w.Write((uint)data.Length);
            w.Write((ushort)text.Length);
            w.Write((ushort)extra.Length);
            w.Write((ushort)0);
            w.Write((ushort)0);
            w.Write((ushort)0);
            w.Write(0u);
            w.Write(offset);
            w.Write(text);
            w.Write(extra);
        }

        return new(name, offset, central.ToArray());
    }
}
