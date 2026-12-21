using System.Buffers.Binary;
using System.Text;

namespace DIPlaybox.Core;

public sealed record DctEntry(uint Hash, string Value, int SlotOffset, int ValueOffset, int ByteLength);
/// <summary>DICT v0x2000, based on Kokonotcu's DisneyInfinityTools dct.py / FORMATS.md (MIT).</summary>
public sealed class NativeDictionaryDocument
{
    public const int MaxBytes = 64 * 1024 * 1024;
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private readonly byte[] original;
    private readonly List<DctEntry> entries = [];
    private readonly Dictionary<uint, int> indices = [];
    private readonly Dictionary<uint, string> edits = [];
    private readonly Stack<(uint Hash, string Before, string After)> undo = new(), redo = new();
    public uint Seed
    {
        get;
    }
    public int SlotCount
    {
        get;
    }
    public IReadOnlyList<DctEntry> Entries
    {
        get;
    }
    public bool CanWrite
    {
        get;
    }
    public bool Dirty => edits.Count != 0;
    public bool CanUndo => undo.Count != 0;
    public bool CanRedo => redo.Count != 0;

    public NativeDictionaryDocument(byte[] bytes)
    {
        if (bytes.Length < 45 || bytes.Length > MaxBytes || !bytes.AsSpan().StartsWith("DICT"u8))
            throw new InvalidDataException("Unsupported or oversized DICT file.");
        uint Read(int offset) => BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(offset, 4));
        if (Read(4) != 0x2000 || Read(12) != 0x13 || Read(20) != 1 || Read(28) != 0)
            throw new InvalidDataException("Unsupported DICT revision or container records.");
        Seed = Read(8);
        uint count = Read(16);
        long end = 32L + count * 12L;
        if (count == 0 || count > 1_000_000 || end >= bytes.Length || Read(24) != end - 25)
            throw new InvalidDataException("Invalid DICT table bounds.");
        SlotCount = (int)count;
        original = (byte[])bytes.Clone();
        var table = new DctEntry?[SlotCount];
        var strings = new Dictionary<int, (string Value, int Length)>();
        for (int p = (int)end; p < bytes.Length;)
        {
            int terminator = Array.IndexOf(bytes, (byte)0, p);
            if (terminator < 0)
                throw new InvalidDataException("Unterminated DICT string pool.");
            int length = terminator - p;
            strings.Add(p, (Utf8.GetString(bytes, p, length), length));
            p = terminator + 1;
        }

        int firstEmpty = -1;
        for (int slot = 0; slot < SlotCount; slot++)
        {
            int offset = 32 + slot * 12;
            uint hash = Read(offset), rel = Read(offset + 4), reserved = Read(offset + 8);
            if (hash == 0 && rel == 0 && reserved == 0)
            {
                if (firstEmpty < 0)
                    firstEmpty = slot;
                continue;
            }

            long valueOffset = offset + 5L + unchecked((int)rel);
            if (rel == 0 || reserved != 0 || valueOffset < end || valueOffset >= bytes.Length ||
                !strings.TryGetValue((int)valueOffset, out var value))
                throw new InvalidDataException($"Invalid DICT slot at 0x{offset:X}.");
            table[slot] = new(hash, value.Value, offset, (int)valueOffset, value.Length);
        }

        if (firstEmpty < 0)
            throw new InvalidDataException("DICT table has no empty slot.");
        // Walking around the table from an empty slot preserves canonical insertion order.
        int clusterStart = firstEmpty + 1;
        for (int i = firstEmpty + 1; i < firstEmpty + SlotCount; i++)
        {
            var entry = table[i % SlotCount];
            if (entry == null)
            {
                clusterStart = i + 1;
                continue;
            }

            int home = (int)(entry.Hash % count);
            if (home <= firstEmpty)
                home += SlotCount;
            if (home < clusterStart || home > i || !indices.TryAdd(entry.Hash, entries.Count))
                throw new InvalidDataException("DICT hash is duplicated or unreachable by probing.");
            entries.Add(entry);
        }

        Entries = entries.AsReadOnly();
        CanWrite = Build().AsSpan().SequenceEqual(original);
    }

    public string Value(uint hash) => edits.TryGetValue(hash, out var value) ? value : entries[indices[hash]].Value;
    public void SetValue(uint hash, string value)
    {
        if (!CanWrite)
            throw new InvalidOperationException("This dictionary is inspection-only.");
        ValidateValue(value);
        string before = Value(hash);
        if (before == value)
            return;
        Apply(hash, value);
        undo.Push((hash, before, value));
        redo.Clear();
    }

    private static void ValidateValue(string value)
    {
        if (value.Contains('\0') || Utf8.GetByteCount(value) > MaxBytes)
            throw new InvalidDataException("Invalid DICT string.");
    }

    private void Apply(uint hash, string value)
    {
        if (entries[indices[hash]].Value == value)
            edits.Remove(hash);
        else
            edits[hash] = value;
    }

    public void Undo()
    {
        if (undo.TryPop(out var change))
        {
            Apply(change.Hash, change.Before);
            redo.Push(change);
        }
    }

    public void Redo()
    {
        if (redo.TryPop(out var change))
        {
            Apply(change.Hash, change.After);
            undo.Push(change);
        }
    }

    public void Discard()
    {
        edits.Clear();
        undo.Clear();
        redo.Clear();
    }

    public byte[] Export()
    {
        if (!CanWrite)
            throw new InvalidOperationException("This dictionary is inspection-only.");
        byte[] result = Build();
        var check = new NativeDictionaryDocument(result);
        if (!check.CanWrite || check.Seed != Seed || check.Entries.Count != Entries.Count || Entries.Any(e =>
            check.Value(e.Hash) != Value(e.Hash)))
            throw new InvalidDataException("DICT export readback failed.");
        return result;
    }

    public void SaveCopy(string path)
    {
        byte[] bytes = Export();
        using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
        output.Write(bytes);
    }

    private byte[] Build()
    {
        // Keep the original hash table and slot placement. Rebuild the canonical string pool.
        int end = 32 + SlotCount * 12;
        var header = original.AsSpan(0, end).ToArray();
        using var pool = new MemoryStream();
        pool.WriteByte(0);
        var offsets = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            [""] = 0
        };
        foreach (var entry in entries.OrderBy(e => e.SlotOffset))
        {
            string value = Value(entry.Hash);
            if (!offsets.TryGetValue(value, out int offset))
            {
                offset = checked((int)pool.Length);
                int size = Utf8.GetByteCount(value);
                if (end + pool.Length + size + 1 > MaxBytes)
                    throw new InvalidDataException("DICT exceeds size limit.");
                offsets.Add(value, offset);
                pool.Write(Utf8.GetBytes(value));
                pool.WriteByte(0);
            }

            BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(entry.SlotOffset + 4, 4), end +
                offset - entry.SlotOffset - 5);
        }

        using var output = new MemoryStream();
        output.Write(header);
        pool.Position = 0;
        pool.CopyTo(output);
        return output.ToArray();
    }

    public Dictionary<uint, string> ResolveNames(IEnumerable<NativeDictionaryDocument> companions)
    {
        var result = new Dictionary<uint, string>();
        var ambiguous = new HashSet<uint>();
        foreach (var companion in companions)
            foreach (var entry in companion.Entries)
            {
                string name = entry.Value;
                if (!TryHashName(name, Seed, out uint hash) || !indices.ContainsKey(hash) || ambiguous.Contains(hash))
                    continue;
                if (result.TryGetValue(hash, out string? prior) && prior != name)
                {
                    result.Remove(hash);
                    ambiguous.Add(hash);
                }
                else
                    result.TryAdd(hash, name);
            }

        return result;
    }

    public static bool TryHashName(string name, uint seed, out uint hash)
    {
        name = name.Replace('…', '&');
        hash = 0;
        if (name.Any(c => c > 255 || c == '\0'))
            return false;
        byte[] bytes = Encoding.Latin1.GetBytes(name);
        unchecked
        {
            uint a = 0x9e3779b9, b = a, c = seed;
            int i = 0;
            for (; i + 12 <= bytes.Length; i += 12)
            {
                a += BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(i));
                b += BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(i + 4));
                c += BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(i + 8));
                Mix(ref a, ref b, ref c);
            }

            c += (uint)bytes.Length;
            for (int j = 0; i + j < bytes.Length; j++)
            {
                uint v = bytes[i + j];
                if (j < 4)
                    a += v << (8 * j);
                else if (j < 8)
                    b += v << (8 * (j - 4));
                else
                    c += v << (8 * (j - 7));
            }

            Mix(ref a, ref b, ref c);
            hash = c;
            return true;
        }
    }

    private static void Mix(ref uint a, ref uint b, ref uint c)
    {
        unchecked
        {
            a = (a - b - c) ^ (c >> 13);
            b = (b - c - a) ^ (a << 8);
            c = (c - a - b) ^ (b >> 13);
            a = (a - b - c) ^ (c >> 12);
            b = (b - c - a) ^ (a << 16);
            c = (c - a - b) ^ (b >> 5);
            a = (a - b - c) ^ (c >> 3);
            b = (b - c - a) ^ (a << 10);
            c = (c - a - b) ^ (b >> 15);
        }
    }
}
