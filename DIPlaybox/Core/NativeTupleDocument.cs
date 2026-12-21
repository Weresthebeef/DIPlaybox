using System.Globalization;
using System.Text;

namespace DIPlaybox.Core;

public enum TupleShape
{
    Node = 1,
    List = 2,
    Scalar = 3
}

public enum TupleValueKind
{
    None,
    Name,
    Float,
    Integer,
    Blob
}

/// <summary>The native type bitfield, independent of the asset's semantic record names.</summary>
public readonly record struct TupleLayout(TupleShape Shape, TupleValueKind Kind, bool Keyed, int CountWidth,
    int ElementWidth)
{
    public static bool TryDecode(int type, out TupleLayout layout)
    {
        layout = default;
        if (type is < 0 or > 0x3FF)
            return false;
        int shape = type & 3, kind = (type >> 3) & 7;
        bool keyed = (type & 4) != 0;
        int countWidth = ((type >> 6) & 3) + 1, intWidth = ((type >> 8) & 3) + 1;
        if (shape == 1 && kind == 0 && countWidth == 1 && intWidth == 1)
        {
            layout = new(TupleShape.Node, TupleValueKind.None, keyed, 0, 0);
            return true;
        }

        if (shape is not (2 or 3) || kind is < 1 or > 4 || (kind != 3 && intWidth != 1) || (shape == 3 && kind != 4 &&
            countWidth != 1))
            return false;
        layout = new((TupleShape)shape, (TupleValueKind)kind, keyed, shape == 2 || kind == 4 ? countWidth : 0,
            kind switch
            {
                1 => 2,
                2 => 4,
                3 => intWidth,
                _ => 1
            });
        return true;
    }
}

public sealed record NativeTupleName(int Index, int Offset, int ByteLength, string Value);
public sealed record NativeTupleRecord(
    int Index,
    int Offset,
    int Length,
    int Depth,
    int Type,
    ushort NameIndex,
    string Name,
    int ParentIndex,
    string Pool,
    TupleLayout Layout,
    int KeyOffset,
    int CountOffset,
    int ValueOffset,
    int Count
);
/// <summary>
/// Native OCT/MER/MERDEBUG/BENT/BANM/BCT container inspection and fixed-width editing.
/// Based on the measured bitfield in DisneyInfinityTools FORMATS.md section 3 and oct.py
/// (Kokonotcu, MIT) and existing DIPlaybox endian-aware tuple research.
/// The original byte representation is retained, including unknown header and trailing bytes.
/// </summary>
public sealed class NativeTupleDocument
{
    public const int HeaderSize = 0x3C;
    public const int MaxBytes = 64 * 1024 * 1024;
    public const int MaxRecords = 1_000_000;
    private const int MaxEditableValues = 4096;
    private static readonly CultureInfo Culture = CultureInfo.InvariantCulture;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private readonly byte[] original;
    private readonly byte[] data;
    private readonly List<NativeTupleRecord> records = [];
    private readonly List<string> names = [];
    private readonly List<NativeTupleName> nameEntries = [];
    private readonly List<string> issues = [];
    private readonly Stack<Change> undo = new(), redo = new();
    private sealed record Change(int Offset, byte[] Before, byte[] After);
    public IReadOnlyList<NativeTupleRecord> Records
    {
        get;
    }
    public IReadOnlyList<string> Names
    {
        get;
    }
    public IReadOnlyList<NativeTupleName> NameEntries
    {
        get;
    }
    public IReadOnlyList<string> Issues
    {
        get;
    }
    public bool BigEndian
    {
        get;
    }
    public uint VersionBits
    {
        get;
    }
    public int NameTableSize
    {
        get;
    }
    public int RecordDataSize
    {
        get;
    }
    public uint DeclaredRecordCount
    {
        get;
    }
    public int ParsedEnd
    {
        get; private set;
    }
    public int Length => data.Length;
    public bool CanWrite => issues.Count == 0;
    public bool CanUndo => undo.Count > 0;
    public bool CanRedo => redo.Count > 0;
    public bool Dirty => !data.AsSpan().SequenceEqual(original);

    public NativeTupleDocument(byte[] source)
    {
        if (source.Length is < HeaderSize or > MaxBytes)
            throw new InvalidDataException("Tuple file size must be 60 bytes to 64 MiB.");
        BigEndian = source.AsSpan(0, 4).SequenceEqual(new byte[] { 0x45, 1, 0x76, 0x29 });
        if (!BigEndian && !source.AsSpan(0, 4).SequenceEqual(new byte[] { 0x29, 0x76, 1, 0x45 }))
            throw new InvalidDataException("Unsupported tuple magic.");
        original = (byte[])source.Clone();
        data = (byte[])source.Clone();
        Records = records.AsReadOnly();
        Names = names.AsReadOnly();
        NameEntries = nameEntries.AsReadOnly();
        Issues = issues.AsReadOnly();
        VersionBits = Read(4, 4);
        if (VersionBits != 0x3F8CCCCD || Read(8, 4) != 0)
            AddIssue("Unknown tuple header revision; inspection only.");
        uint nameBytes = Read(12, 4), recordBytes = Read(16, 4);
        DeclaredRecordCount = Read(20, 4);
        if (HeaderSize + (long)nameBytes + recordBytes > data.Length)
            throw new InvalidDataException("Declared tuple sections exceed the file size.");
        NameTableSize = (int)nameBytes;
        RecordDataSize = (int)recordBytes;
        int start = HeaderSize + NameTableSize, end = start + RecordDataSize;
        if (end != data.Length)
            AddIssue("Undeclared trailing bytes preserved; writing is unavailable.");
        for (int pos = HeaderSize; pos < start;)
        {
            int terminator = Array.IndexOf(data, (byte)0, pos, start - pos);
            if (terminator < 0 || names.Count == 65536)
                throw new InvalidDataException("Invalid or oversized tuple name table.");
            var bytes = data.AsSpan(pos, terminator - pos);
            string name;
            try
            {
                name = StrictUtf8.GetString(bytes);
            }
            catch (DecoderFallbackException)
            {
                name = Encoding.Latin1.GetString(bytes);
            }

            nameEntries.Add(new(names.Count, pos, terminator - pos + 1, name));
            names.Add(name);
            pos = terminator + 1;
        }

        int[] parents = Enumerable.Repeat(-1, 64).ToArray();
        int previousDepth = -1;
        int p = start;
        while (p < end)
        {
            if (records.Count == MaxRecords)
            {
                AddIssue("Record inspection limit reached; remaining data preserved.");
                break;
            }

            if (end - p < 4)
            {
                AddIssue($"Unparsed record tail at 0x{p:X}.");
                break;
            }

            uint flag = Read(p, 2);
            int depth = (int)(flag >> 10), type = (int)(flag & 0x3FF);
            ushort nameIndex = (ushort)Read(p + 2, 2);
            if (!TupleLayout.TryDecode(type, out var layout))
            {
                AddIssue($"Unknown record type 0x{type:X3} at 0x{p:X}; remaining bytes preserved.");
                break;
            }

            int cursor = p + 4;
            int keyOffset = layout.Keyed ? cursor : -1;
            int countOffset = layout.CountWidth > 0 ? cursor + (layout.Keyed ? 2 : 0) : -1;
            int metadataLength = (layout.Keyed ? 2 : 0) + layout.CountWidth;
            if (metadataLength > end - cursor)
            {
                AddIssue($"Truncated record metadata at 0x{p:X}.");
                break;
            }

            cursor += metadataLength;
            uint count = layout.CountWidth > 0 ? Read(countOffset,
                layout.CountWidth) : layout.Shape == TupleShape.Node ? 0u : 1u;
            long byteLength = (long)count * layout.ElementWidth;
            if (count > int.MaxValue || byteLength > end - cursor)
            {
                AddIssue($"Truncated or oversized record at 0x{p:X}.");
                break;
            }

            bool validRefs = nameIndex < names.Count && (!layout.Keyed || Read(keyOffset, 2) < names.Count);
            if (layout.Kind == TupleValueKind.Name)
                for (int i = 0; i < count; i++)
                    if (Read(cursor + i * 2, 2) >= names.Count)
                    {
                        validRefs = false;
                        break;
                    }

            if (!validRefs)
                AddIssue($"Invalid name-table reference at 0x{p:X}.");
            if (layout.CountWidth == 4)
                AddIssue($"Unverified four-byte count at 0x{p:X}; inspection only.");
            if (previousDepth < 0 ? depth > 1 : depth > previousDepth + 1)
                AddIssue($"Unexpected hierarchy level at 0x{p:X}.");
            for (int level = depth; level < parents.Length; level++)
                parents[level] = -1;
            int parent = -1;
            for (int level = depth - 1; level >= 0; level--)
                if (parents[level] >= 0)
                {
                    parent = parents[level];
                    break;
                }

            string name = Name(nameIndex);
            string pool = name.EndsWith("Pool",
                StringComparison.Ordinal) ? name : parent < 0 ? "" : records[parent].Pool;
            int next = checked(cursor + (int)byteLength);
            var record = new NativeTupleRecord(
                records.Count,
                p,
                next - p,
                depth,
                type,
                nameIndex,
                name,
                parent,
                pool,
                layout,
                keyOffset,
                countOffset,
                cursor,
                (int)count
            );
            parents[depth] = records.Count;
            records.Add(record);
            previousDepth = depth;
            p = next;
        }

        ParsedEnd = p;
        if (DeclaredRecordCount != 0 && DeclaredRecordCount != records.Count)
            AddIssue($"Declared record count {DeclaredRecordCount:N0} differs from parsed count {records.Count:N0}.");
    }

    private void AddIssue(string message)
    {
        if (issues.Count < 128)
            issues.Add(message);
        else if (issues.Count == 128)
            issues.Add("Further validation issues omitted from display.");
    }

    public string Name(uint index) => index < names.Count ? names[(int)index] : $"?{index}";
    public uint? KeyIndex(NativeTupleRecord record)
    {
        RequireRecord(record);
        return record.KeyOffset < 0 ? null : Read(record.KeyOffset, 2);
    }

    public bool CanEditValues(NativeTupleRecord record) => CanWrite && Owns(record) &&
        record.Count is > 0 and <= MaxEditableValues &&
        record.Layout.Kind is TupleValueKind.Float or TupleValueKind.Integer or TupleValueKind.Name;
    public bool CanEditKey(NativeTupleRecord record) => CanWrite && Owns(record) && record.Layout.Keyed;
    private bool Owns(NativeTupleRecord record) => record.Index >= 0 && record.Index < records.Count &&
        ReferenceEquals(records[record.Index], record);
    private void RequireRecord(NativeTupleRecord record)
    {
        if (!Owns(record))
            throw new ArgumentException("Record does not belong to this document.");
    }

    private uint Read(int offset, int width)
    {
        uint result = 0;
        for (int i = 0; i < width; i++)
            result = (result << 8) | data[offset + (BigEndian ? i : width - 1 - i)];
        return result;
    }

    private byte[] Encode(uint value, int width)
    {
        byte[] result = new byte[width];
        for (int i = 0; i < width; i++)
            result[BigEndian ? width - 1 - i : i] = (byte)(value >> (i * 8));
        return result;
    }

    public string Values(NativeTupleRecord record, bool forEdit = false, int limit = 128)
    {
        RequireRecord(record);
        if (record.Layout.Kind == TupleValueKind.Blob)
        {
            int size = Math.Min(record.Count, 128);
            return Convert.ToHexString(data.AsSpan(record.ValueOffset, size)) +
                (size < record.Count ? $" … ({record.Count:N0} bytes)" : "");
        }

        if (record.Layout.Shape == TupleShape.Node)
            return "";
        var layout = record.Layout;
        int count = Math.Min(
            record.Count,
            forEdit && CanEditValues(record) ? MaxEditableValues : Math.Clamp(limit, 1, MaxEditableValues)
        );
        var values = new string[count];
        for (int i = 0; i < count; i++)
        {
            uint bits = Read(record.ValueOffset + i * layout.ElementWidth, layout.ElementWidth);
            values[i] = layout.Kind switch
            {
                TupleValueKind.Name => forEdit ? bits.ToString(Culture) : $"{bits}: {Name(bits)}",
                TupleValueKind.Float => FloatValue(bits, forEdit),
                TupleValueKind.Integer => Signed(bits, layout.ElementWidth).ToString(Culture),
                _ => bits.ToString(Culture)
            };
        }

        return string.Join(", ", values) + (count < record.Count ? $" … ({record.Count:N0} values)" : "");
    }

    private static long Signed(uint value, int width)
    {
        long sign = 1L << (width * 8 - 1);
        return (value & sign) == 0 ? value : (long)value - (1L << (width * 8));
    }

    private static string FloatValue(uint bits, bool forEdit)
    {
        float value = BitConverter.UInt32BitsToSingle(bits);
        if (!float.IsFinite(value))
            return forEdit ? $"0x{bits:X8}" : $"{value} (0x{bits:X8})";
        // Preserve negative zero's bit pattern in edit defaults.
        return bits == 0x80000000 ? "0x80000000" : value.ToString("R", Culture);
    }

    public bool SetValues(NativeTupleRecord record, string text)
    {
        if (!CanEditValues(record))
            throw new InvalidOperationException("This record is read-only.");
        string[] parts = text.Split(',', StringSplitOptions.TrimEntries);
        if (parts.Length != record.Count)
            throw new FormatException($"Expected exactly {record.Count} values; list length is fixed.");
        var layout = record.Layout;
        var replacement = new byte[record.Count * layout.ElementWidth];
        for (int i = 0; i < parts.Length; i++)
        {
            uint value;
            if (layout.Kind == TupleValueKind.Name)
            {
                if (!uint.TryParse(parts[i], NumberStyles.None, Culture, out value) || value >= names.Count)
                    throw new FormatException($"Value {i + 1} is not an existing name-table index.");
            }
            else if (layout.Kind == TupleValueKind.Float && !parts[i].StartsWith("0x",
                StringComparison.OrdinalIgnoreCase))
            {
                if (!float.TryParse(parts[i], NumberStyles.Float, Culture, out float number) || !float.IsFinite(number))
                    throw new FormatException($"Value {i + 1} must be finite or an explicit hexadecimal bit pattern.");
                value = BitConverter.SingleToUInt32Bits(number);
            }
            else
                value = ParseBits(parts[i], layout.ElementWidth);
            Encode(value, layout.ElementWidth).CopyTo(replacement, i * layout.ElementWidth);
        }

        return Apply(record.ValueOffset, replacement);
    }

    private static uint ParseBits(string text, int width)
    {
        ulong max = (1UL << (width * 8)) - 1;
        if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            if (uint.TryParse(text.AsSpan(2), NumberStyles.AllowHexSpecifier, Culture, out uint raw) && raw <= max)
                return raw;
            throw new FormatException($"Hexadecimal value exceeds {width} bytes.");
        }

        long minimum = -(1L << (width * 8 - 1));
        if (long.TryParse(text, NumberStyles.Integer, Culture, out long value) && value >= minimum &&
            value <= (long)max)
            return (uint)((ulong)value & max);
        throw new FormatException($"Integer value exceeds {width} bytes.");
    }

    public bool SetKey(NativeTupleRecord record, uint nameIndex)
    {
        if (!CanEditKey(record) || nameIndex >= names.Count)
            throw new InvalidOperationException("Invalid or read-only name reference.");
        return Apply(record.KeyOffset, Encode(nameIndex, 2));
    }

    private bool Apply(int offset, byte[] replacement)
    {
        var current = data.AsSpan(offset, replacement.Length);
        if (current.SequenceEqual(replacement))
            return false;
        undo.Push(new(offset, current.ToArray(), replacement));
        replacement.CopyTo(current);
        redo.Clear();
        return true;
    }

    public void Undo()
    {
        if (!undo.TryPop(out var change))
            return;
        change.Before.CopyTo(data, change.Offset);
        redo.Push(change);
    }

    public void Redo()
    {
        if (!redo.TryPop(out var change))
            return;
        change.After.CopyTo(data, change.Offset);
        undo.Push(change);
    }

    public void Discard()
    {
        original.CopyTo(data, 0);
        undo.Clear();
        redo.Clear();
    }

    public byte[] ReadRange(int offset, int count, bool originalBytes = false)
    {
        if (offset < 0 || count < 0 || offset > data.Length - count)
            throw new ArgumentOutOfRangeException(nameof(offset));
        return (originalBytes ? original : data).AsSpan(offset, count).ToArray();
    }

    // All supported edits preserve offsets and record widths. Reparse before exposing a save.
    public byte[] Export()
    {
        if (!CanWrite)
            throw new InvalidOperationException("Unvalidated tuple variant is read-only.");
        if (!Dirty)
            return (byte[])original.Clone();
        var check = new NativeTupleDocument(data);
        if (!check.CanWrite || !check.Records.SequenceEqual(records))
            throw new InvalidDataException("Edited tuple failed structural readback.");
        return (byte[])data.Clone();
    }

    public void SaveCopy(string destination)
    {
        byte[] bytes = Export();
        using var stream = new FileStream(destination, FileMode.CreateNew, FileAccess.Write);
        stream.Write(bytes);
    }
}
