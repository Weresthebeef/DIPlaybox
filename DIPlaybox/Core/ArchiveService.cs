using System.IO.Compression;
using System.Text;

namespace DIPlaybox.Core;

public enum ArchiveKind
{
    StandardZip,
    DisneyInfinity
}

public sealed record ArchiveItem(string Name, long Size, long PackedSize, string Method, uint? Crc, long Offset = -1);
public sealed class ArchiveService : IDisposable
{
    private const int MaxItemBytes = 512 * 1024 * 1024;
    private const int MaxEntries = 100_000;
    public ArchiveEncryptionProfile EncryptionProfile
    {
        get;
    }
    public string PathName
    {
        get;
    }
    public ArchiveKind Kind
    {
        get;
    }
    public IReadOnlyList<ArchiveItem> Items
    {
        get;
    }

    private readonly FileStream file;
    private readonly ZipArchive? zip;
    private readonly Dictionary<ArchiveItem, ZipArchiveEntry> standardEntries = new(ReferenceEqualityComparer.Instance);
    private readonly object ioLock = new();
    private readonly HashSet<ArchiveItem> indexedItems;
    public ArchiveService(string path) : this(path, default, null)
    {
    }

    public ArchiveService(string path, CancellationToken token, Action<int, int>? report)
    {
        token.ThrowIfCancellationRequested();
        PathName = Path.GetFullPath(path);
        file = File.Open(PathName, FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            if (file.Length < 8)
                throw new InvalidDataException("File is too small to be a supported archive.");
            byte[] start = ReadExact(file, 8);
            EncryptionProfile = ArchiveEncryption.Detect(start);
            if (EncryptionProfile == ArchiveEncryptionProfile.StandardZip)
            {
                Kind = ArchiveKind.StandardZip;
                file.Position = 0;
                zip = new ZipArchive(file, ZipArchiveMode.Read, leaveOpen: true);
                if (zip.Entries.Count > MaxEntries)
                    throw new InvalidDataException("Too many entries.");
                var entries = zip.Entries;
                var items = new List<ArchiveItem>(entries.Count);
                foreach (var e in entries)
                {
                    token.ThrowIfCancellationRequested();
                    var item = new ArchiveItem(e.FullName.Replace('\\', '/'), e.Length, e.CompressedLength, "ZIP",
                        e.Crc32);
                    items.Add(item);
                    standardEntries.Add(item, e);
                    report?.Invoke(items.Count, entries.Count);
                }

                Items = items;
            }
            else
            {
                Kind = ArchiveKind.DisneyInfinity;
                if (EncryptionProfile == ArchiveEncryptionProfile.PlainIndexed)
                    throw new NotSupportedException("Plain PK-FFFF index detected; its member profile is not validated.");
                if (EncryptionProfile == ArchiveEncryptionProfile.Unknown)
                    throw new InvalidDataException("Unrecognized archive signature.");
                byte[] h = Decode(start);
                if (h[0] != 'P' || h[1] != 'K' || h[2] != 255 || h[3] != 255)
                    throw new InvalidDataException("Not a standard ZIP or supported Disney Infinity archive.");
                uint count = BitConverter.ToUInt32(h, 4);
                if (count > MaxEntries || 8L + count * 8L > file.Length)
                    throw new InvalidDataException("Invalid DI archive table.");
                file.Position = 0;
                byte[] table = Decode(ReadExact(file, checked(8 + (int)count * 8)));
                // Visit headers in physical order to reduce seeks, preserving table order in the UI.
                var items = new ArchiveItem[(int)count];
                int done = 0;
                long previousEnd = table.Length;
                report?.Invoke(0, items.Length);
                foreach (int i in Enumerable.Range(0, items.Length).OrderBy(index => BitConverter.ToUInt32(table, 12 +
                    index * 8)))
                {
                    token.ThrowIfCancellationRequested();
                    // 8-byte table record: CRC/hash (4) + local-header offset (4).
                    long offset = BitConverter.ToUInt32(table, 12 + i * 8);
                    if (offset < previousEnd || offset + 30 > file.Length)
                        throw new InvalidDataException($"Invalid or overlapping entry offset at {i}.");
                    file.Position = offset;
                    byte[] local = Decode(ReadExact(file, 30));
                    if (BitConverter.ToUInt32(local, 0) != 0x04034b50)
                        throw new InvalidDataException($"Invalid local ZIP header at {offset:X}.");
                    int nameLength = BitConverter.ToUInt16(local, 26);
                    int extraLength = BitConverter.ToUInt16(local, 28);
                    int prefix = checked(30 + nameLength + extraLength);
                    uint packed = BitConverter.ToUInt32(local, 18);
                    uint size = BitConverter.ToUInt32(local, 22);
                    ushort method = BitConverter.ToUInt16(local, 8);
                    uint crc = BitConverter.ToUInt32(local, 14);
                    if (size > MaxItemBytes || packed > MaxItemBytes || offset + prefix + packed > file.Length)
                        throw new InvalidDataException("Entry exceeds limits or archive bounds.");
                    previousEnd = offset + prefix + packed;
                    file.Position = offset;
                    byte[] metadata = Decode(ReadExact(file, prefix));
                    string name = Encoding.Latin1.GetString(metadata, 30, nameLength).Replace('\\', '/');
                    items[i] = new ArchiveItem(name, size, packed, method switch
                    {
                        0 => "Stored",
                        8 => "Deflate",
                        _ => $"Method {method}"
                    }, crc, offset);
                    report?.Invoke(++done, items.Length);
                }

                Items = items;
            }
        }
        catch
        {
            zip?.Dispose();
            file.Dispose();
            throw;
        }

        indexedItems = Items.ToHashSet();
    }

    public static bool IsStandardZip(ReadOnlySpan<byte> h) =>
        ArchiveEncryption.Detect(h) == ArchiveEncryptionProfile.StandardZip;
    public byte[] Read(ArchiveItem item)
    {
        if (!indexedItems.Contains(item))
            throw new ArgumentException("Entry does not belong to this archive.");
        if (item.Size > MaxItemBytes)
            throw new InvalidDataException("Entry exceeds size limit.");
        lock (ioLock)
        {
            if (Kind == ArchiveKind.StandardZip)
            {
                if (!standardEntries.TryGetValue(item, out var entry))
                    throw new ArgumentException("Entry does not belong to this archive.");
                using var input = entry.Open();
                byte[] bytes = ReadExact(input, checked((int)item.Size));
                if (input.ReadByte() != -1 || Crc32(bytes) != item.Crc)
                    throw new InvalidDataException($"CRC/size mismatch: {item.Name}");
                return bytes;
            }

            file.Position = item.Offset;
            byte[] local = Decode(ReadExact(file, 30));
            int prefix = 30 + BitConverter.ToUInt16(local, 26) + BitConverter.ToUInt16(local, 28);
            int packed = checked((int)item.PackedSize);
            // The local record restarts CTR at zero. Payload encryption continues at the
            // actual local-header + filename + extra length, including unaligned offsets.
            file.Position = item.Offset + prefix;
            byte[] payload = ReadExact(file, packed);
            int encryptedLength = ArchiveEncryption.EncryptedPayloadLength(item.Name, packed);
            ArchiveEncryption.TransformInPlace(payload.AsSpan(0, encryptedLength), EncryptionProfile, prefix);
            byte[] result;
            if (item.Method == "Stored")
                result = payload;
            else if (item.Method == "Deflate")
            {
                using var ms = new MemoryStream(payload);
                using var ds = new DeflateStream(ms, CompressionMode.Decompress);
                result = ReadExact(ds, checked((int)item.Size));
                if (ds.ReadByte() != -1)
                    throw new InvalidDataException("Expanded size exceeds header.");
            }
            else
                throw new NotSupportedException($"Compression {item.Method} is not supported yet.");
            if (result.LongLength != item.Size || Crc32(result) != item.Crc)
                throw new InvalidDataException($"CRC/size mismatch: {item.Name}");
            return result;
        }
    }

    public void Extract(IEnumerable<ArchiveItem> selected, string destination, IProgress<int>? progress = null)
    {
        string root = Path.GetFullPath(destination);
        Directory.CreateDirectory(root);
        string prefix = root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var list = selected.ToList();
        long total = 0;
        for (int i = 0; i < list.Count; i++)
        {
            var item = list[i];
            string name = item.Name.Replace('\\', '/');
            if (name.StartsWith('/') || name.Contains(':') || name.Split('/').Any(x => x == ".."))
                throw new InvalidDataException($"Unsafe path: {name}");
            string target = Path.GetFullPath(Path.Combine(root, name.Replace('/', Path.DirectorySeparatorChar)));
            if (!target.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Unsafe path: {name}");
            if (name.EndsWith('/'))
                Directory.CreateDirectory(target);
            else
            {
                total += item.Size;
                if (total > 4L * 1024 * 1024 * 1024)
                    throw new InvalidDataException("Extraction exceeds 4 GiB safety limit.");
                byte[] bytes = Read(item);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.WriteAllBytes(target, bytes);
            }

            progress?.Report((i + 1) * 100 / Math.Max(1, list.Count));
        }
    }

    public void Dispose()
    {
        zip?.Dispose();
        file.Dispose();
    }

    private static byte[] ReadExact(Stream s, int count)
    {
        if (count < 0 || count > MaxItemBytes)
            throw new InvalidDataException("Entry size exceeds limit.");
        byte[] bytes = new byte[count];
        int p = 0, n;
        while (p < count && (n = s.Read(bytes, p, count - p)) > 0)
            p += n;
        if (p != count)
            throw new EndOfStreamException("Unexpected end of archive.");
        return bytes;
    }

    private byte[] Decode(byte[] input) => ArchiveEncryption.Transform(input, EncryptionProfile);
    // Existing standalone audio and game-file callers use the default DI key.
    internal static byte[] Ctr(byte[] input) => ArchiveEncryption.Transform(input, ArchiveEncryptionProfile.StandardDi);
    private static readonly uint[] CrcTable = BuildCrcTable();
    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint i = 0; i < table.Length; i++)
        {
            uint crc = i;
            for (int bit = 0; bit < 8; bit++)
                crc = (crc >> 1) ^ ((crc & 1) != 0 ? 0xEDB88320u : 0);
            table[i] = crc;
        }

        return table;
    }

    internal static uint Crc32(ReadOnlySpan<byte> bytes)
    {
        uint crc = uint.MaxValue;
        foreach (byte value in bytes)
            crc = (crc >> 8) ^ CrcTable[(crc ^ value) & 255];
        return ~crc;
    }
}
