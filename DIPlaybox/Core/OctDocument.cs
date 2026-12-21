using System.Globalization;
using System.Text;

namespace DIPlaybox.Core;

internal sealed record OctRecord(int Offset, int Depth, int Type, string Name,
    int ValueOffset, int Count, int Width, string Label, bool Editable);

internal sealed class OctDocument
{
    public const int MaxBytes = 64 * 1024 * 1024;
    private const int HeaderSize = 60;
    private static readonly CultureInfo NumberCulture = CultureInfo.InvariantCulture;
    private readonly byte[] data;
    private readonly List<OctRecord> records = new();
    public IReadOnlyList<OctRecord> Records => records;
    public bool BigEndian
    {
        get;
    }

    public OctDocument(byte[] source, bool meridian = false)
    {
        if (source.Length < HeaderSize || source.Length > MaxBytes)
            throw new InvalidDataException("OCT size must be between 60 bytes and 64 MiB.");
        var magic = source.AsSpan(0, 12);
        BigEndian = magic.SequenceEqual(Convert.FromHexString("450176293F8CCCCD00000000"));
        if (!BigEndian && !magic.SequenceEqual(Convert.FromHexString("29760145CDCC8C3F00000000")))
            throw new InvalidDataException("Unsupported OCT scene signature.");

        data = (byte[])source.Clone();
        long stringSize = Read(12, 4);
        long treeSize = Read(16, 4);
        if (stringSize < 1 || treeSize < 4 || HeaderSize + stringSize + treeSize != data.Length)
            throw new InvalidDataException("OCT section sizes do not match the file.");
        int treeStart = HeaderSize + (int)stringSize;
        var strings = new List<string>();
        for (int start = HeaderSize; start < treeStart;)
        {
            int end = Array.IndexOf(data, (byte)0, start, treeStart - start);
            if (end < 0 || strings.Count == 65536)
                throw new InvalidDataException("Invalid OCT string table.");
            strings.Add(Encoding.UTF8.GetString(data, start, end - start));
            start = end + 1;
        }
        string Name(uint index) => index < strings.Count ? strings[(int)index]
            : throw new InvalidDataException("Invalid OCT string-table reference.");

        int position = treeStart;
        int previousDepth = -1;
        while (position < data.Length)
        {
            int offset = position;
            if (records.Count == 100000)
                throw new InvalidDataException("OCT editor limit is 100,000 records.");
            uint flag = Read(position, 2);
            int depth = (int)(flag >> 10), type = (int)(flag & 1023);
            if (depth > previousDepth + 1 || (records.Count > 0 && depth == 0))
                throw new InvalidDataException($"Invalid OCT nesting at 0x{offset:X}.");
            previousDepth = depth;
            string name = Name(Read(position + 2, 2));
            position += 4;

            // The same scene grammar is used by our OCT research parser and cross-checked with c2ditools.
            var (prefix, countBytes, width, scalar, editable) = type switch
            {
                0x01 => (0, 0, 0, 0, false),
                0x05 or 0x0B => (2, 0, 0, 0, false),
                0x0F => (4, 0, 0, 0, false),
                0x27 when meridian && name == "ResolveAnchorPathName" => (2, 1, 1, 0, false),
                0x1F => (3, 0, 0, 0, false),
                0x13 => (0, 0, 4, 1, true),
                0x1B => (0, 0, 1, 1, true),
                0x11B => (0, 0, 2, 1, true),
                0x21B => (0, 0, 3, 1, true),
                0x31B => (0, 0, 4, 1, true),
                0x12 => (0, 1, 4, 0, true),
                0x52 => (0, 2, 4, 0, true),
                0x16 => (2, 1, 4, 0, true),
                0x56 => (2, 2, 4, 0, true),
                0x0A => (0, 1, 2, 0, false),
                0x4A => (0, 2, 2, 0, false),
                0x1A or 0x23 => (0, 1, 1, 0, false),
                0x11A => (0, 1, 2, 0, false),
                0x21A => (0, 1, 3, 0, false),
                0x5A or 0x63 => (0, 2, 1, 0, false),
                0x15A => (0, 2, 2, 0, false),
                0xA3 => (0, 3, 1, 0, false),
                0x35E => (2, 2, 4, 0, false),
                _ => throw new InvalidDataException($"Unsupported OCT record 0x{type:X} ({name}) at 0x{offset:X}.")
            };
            string label = prefix == 0 ? "" : Name(Read(position, 2));
            if (type == 0x0F)
                label += " / " + Name(Read(position + 2, 2));
            if (type == 0x1F)
                label += " / " + Read(position + 2, 1).ToString(NumberCulture);
            position += prefix;
            int count = countBytes == 0 ? scalar : (int)Read(position, countBytes);
            position += countBytes;
            int byteCount = checked(count * width);
            if (position > data.Length - byteCount)
                throw new InvalidDataException($"Truncated OCT record at 0x{offset:X}.");
            if (type == 0x27 && (label != "BoundObjectName" || count != 16 ||
                data.AsSpan(position, count).IndexOfAnyExcept((byte)0) >= 0))
                throw new InvalidDataException("Unverified Meridian anchor variant.");
            if (type is 0x0A or 0x4A)
                for (int i = 0; i < count; i++)
                    Name(Read(position + i * width, width));
            records.Add(new(offset, depth, type, name, position, count, width, label,
                editable && count is > 0 and <= 256));
            position += byteCount;
        }
    }

    private uint Read(int offset, int width)
    {
        if (offset < 0 || offset > data.Length - width)
            throw new InvalidDataException("Truncated OCT field.");
        uint result = 0;
        for (int i = 0; i < width; i++)
            result = (result << 8) | data[offset + (BigEndian ? i : width - 1 - i)];
        return result;
    }

    private static bool Float(OctRecord record) => record.Type is 0x12 or 0x13 or 0x16 or 0x52 or 0x56;

    public string Values(OctRecord record) => string.Join(", ", Enumerable.Range(0, record.Count).Select(i =>
    {
        uint bits = Read(record.ValueOffset + i * record.Width, record.Width);
        if (Float(record))
            return BitConverter.Int32BitsToSingle(unchecked((int)bits)).ToString("R", NumberCulture);
        return record.Type == 0x1B ? unchecked((sbyte)bits).ToString(NumberCulture) : bits.ToString(NumberCulture);
    }));

    public bool SetValues(OctRecord record, string text)
    {
        if (!record.Editable)
            throw new InvalidOperationException("This record is read-only.");
        var parts = text.Split(',', StringSplitOptions.TrimEntries);
        if (parts.Length != record.Count)
            throw new FormatException($"Enter exactly {record.Count} comma-separated values.");
        var replacement = new byte[record.Count * record.Width];
        for (int i = 0; i < parts.Length; i++)
        {
            uint bits;
            if (Float(record))
            {
                if (!float.TryParse(parts[i], NumberStyles.Float, NumberCulture, out float value) || !float.IsFinite(value))
                    throw new FormatException($"Value {i + 1} must be a finite number. Use a decimal point.");
                bits = BitConverter.SingleToUInt32Bits(value);
            }
            else if (record.Type == 0x1B && sbyte.TryParse(parts[i], NumberStyles.Integer, NumberCulture, out var signed))
                bits = unchecked((byte)signed);
            else if (record.Type != 0x1B && uint.TryParse(parts[i], NumberStyles.Integer, NumberCulture, out var unsigned)
                && unsigned < (1UL << (record.Width * 8)))
                bits = unsigned;
            else
                throw new FormatException($"Value {i + 1} is outside the range for this integer type.");
            for (int b = 0; b < record.Width; b++)
                replacement[i * record.Width + (BigEndian ? record.Width - 1 - b : b)] = (byte)(bits >> (b * 8));
        }
        var destination = data.AsSpan(record.ValueOffset, replacement.Length);
        if (destination.SequenceEqual(replacement))
            return false;
        replacement.AsSpan().CopyTo(destination);
        return true;
    }

    public byte[] Export() => (byte[])data.Clone();

    public void WriteCopy(string path)
    {
        if (!Path.GetExtension(path).Equals(".oct", StringComparison.OrdinalIgnoreCase))
            throw new IOException("Choose an .oct filename.");
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
        stream.Write(data);
    }
}
