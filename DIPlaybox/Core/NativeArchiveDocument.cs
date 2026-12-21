using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace DIPlaybox.Core;

public sealed record ArchiveValidationIssue(string Code, string Message);
public sealed record ArchiveValidationReport(string Profile, int Members, int CheckedMembers,
    IReadOnlyList<ArchiveValidationIssue> Issues, IReadOnlyList<string> Limitations, int Md5Members = 0,
        bool StructuralReadComplete = true)
{
    public bool Valid => StructuralReadComplete && Issues.Count == 0;
    public IReadOnlyDictionary<string, string> Checks => new Dictionary<string, string>
    {
        ["header"] = StructuralReadComplete ? Status("directory-consistency") : "Failed to open",
        ["indexIntegrity"] =
            Profile == nameof(ArchiveEncryptionProfile.StandardZip) ? "Not applicable" : Status("index-offset",
            "index-order", "member-overlap"),
        ["memberBounds"] = Status("member-overlap", "directory-consistency"),
        ["duplicateNames"] = Status("duplicate-name"),
        ["murmurHash3"] =
            Profile == nameof(ArchiveEncryptionProfile.StandardZip) ? "Not applicable" : Status("name-hash"),
        ["decompressionSizeCrc32"] = Status("payload"),
        ["md5Extras"] = Md5Members == 0 ? "Not present" : Status("md5", "md5-extra", "payload"),
        ["centralDirectory"] = Status("directory-consistency", "directory-tail", "extra", "zip64",
            "unsupported-member"),
        ["encryptionProfile"] = Status("open", "payload", "directory-consistency")
    };
    private string Status(params string[] codes) => !StructuralReadComplete ? "Not run" :
        Issues.Any(i => codes.Contains(i.Code)) ? "Failed" : "Passed";
}
public sealed record NativeArchiveMember(ArchiveItem Item, long LocalOffset, long PayloadOffset,
    long LocalEnd, long DirectoryOffset, uint? NameHash, byte[] NameBytes,
    byte[] LocalHeader, byte[] CentralRecord, string? Md5, ushort Flags, ushort Method)
{
    public long EncryptedLength => Item.Name.EndsWith(".dct", StringComparison.OrdinalIgnoreCase)
        ? Item.PackedSize : Math.Min(512, Item.PackedSize);
}
public sealed record ArchiveField(string Name, long Offset, int Length, string Value);

/// <summary>ZIP32/PK-FFFF structural inspection using the existing CRC-checked archive reader.</summary>
public sealed class NativeArchiveDocument : IDisposable
{
    private const int DirectoryLimit = 64 * 1024 * 1024;
    private readonly FileStream source;
    private readonly object io = new();
    private readonly List<ArchiveValidationIssue> structureIssues = [];
    public ArchiveService Archive
    {
        get;
    }
    public string PathName => Archive.PathName;
    public ArchiveEncryptionProfile Profile => Archive.EncryptionProfile;
    public bool Encrypted => Archive.Kind == ArchiveKind.DisneyInfinity;
    public IReadOnlyList<NativeArchiveMember> Members
    {
        get;
    }
    public long DirectoryOffset
    {
        get;
    }
    public long EndOffset
    {
        get;
    }
    public long Length => source.Length;
    internal byte[] EndRecord
    {
        get;
    }
    public byte[] RawSignature => Raw(0, 4);
    public byte[] DecodedSignature => Decode(RawSignature);
    // Only the simple ZIP32 layouts and tested encrypted profiles may be written.
    public bool CanWrite => structureIssues.Count == 0 && Profile is ArchiveEncryptionProfile.StandardZip
        or ArchiveEncryptionProfile.StandardDi or ArchiveEncryptionProfile.PcAlternate or ArchiveEncryptionProfile.ConsoleAlternate;
    public IReadOnlyList<ArchiveValidationIssue> StructureIssues => structureIssues.AsReadOnly();

    public NativeArchiveDocument(string path)
    {
        Archive = new ArchiveService(path);
        try
        {
            source = File.Open(PathName, FileMode.Open, FileAccess.Read, FileShare.Read);
        }
        catch { Archive.Dispose(); throw; }
        try
        {
            (EndOffset, EndRecord) = FindEnd();
            int count = U16(EndRecord, 10);
            long directorySize = U32(EndRecord, 12);
            DirectoryOffset = U32(EndRecord, 16);
            if (U16(EndRecord, 4) != 0 || U16(EndRecord, 6) != 0 || U16(EndRecord, 8) != count ||
                count == ushort.MaxValue || directorySize > DirectoryLimit || DirectoryOffset +
                    directorySize != EndOffset)
                throw new InvalidDataException("Unsupported or inconsistent ZIP32 directory (split, ZIP64 or oversized directory).");
            if (count != Archive.Items.Count)
                throw new InvalidDataException("Index/central-directory count mismatch.");
            byte[] directory = Decode(Raw(DirectoryOffset, (int)directorySize), Encrypted ? 22 : 0);
            var hashes = new Dictionary<long, uint>();
            if (Encrypted)
            {
                byte[] index = Decode(Raw(0, checked(8 + count * 8)));
                if (U32(index, 4) != count)
                    throw new InvalidDataException("Index count mismatch.");
                uint previous = 0;
                for (int i = 0; i < count; i++)
                {
                    uint hash = U32(index, 8 + i * 8), offset = U32(index, 12 + i * 8);
                    if (!hashes.TryAdd(offset, hash))
                        Issue("index-offset", "Duplicate member offset in index.");
                    if (i > 0 && hash < previous)
                        Issue("index-order", "Index hashes are not sorted.");
                    previous = hash;
                }
            }
            var byOffset = Encrypted ? Archive.Items.ToDictionary(i => i.Offset) : null;
            var members = new List<NativeArchiveMember>(count);
            int at = 0;
            for (int i = 0; i < count; i++)
            {
                if (at > directory.Length - 46 || U32(directory, at) != 0x02014B50)
                    throw new InvalidDataException("Invalid central directory record.");
                int nameLength = U16(directory, at + 28), extra = U16(directory, at + 30), comment = U16(directory, at +
                    32);
                int size = checked(46 + nameLength + extra + comment);
                if (size > directory.Length - at)
                    throw new InvalidDataException("Truncated central directory record.");
                byte[] central = directory.AsSpan(at, size).ToArray();
                long offset = U32(central, 42);
                var item = Encrypted ? byOffset!.GetValueOrDefault(offset) : Archive.Items[i];
                if (item == null)
                    throw new InvalidDataException("Central entry has no index member.");
                if (offset + 30 > DirectoryOffset)
                    throw new InvalidDataException("Local header overlaps directory.");
                byte[] local = Decode(Raw(offset, 30));
                if (U32(local, 0) != 0x04034B50)
                    throw new InvalidDataException("Invalid local header.");
                int localName = U16(local, 26), localExtra = U16(local, 28);
                int prefix = 30 + localName + localExtra;
                long payload = offset + prefix, end = payload + item.PackedSize;
                if (end > DirectoryOffset)
                    throw new InvalidDataException("Member payload overlaps directory.");
                local = Decode(Raw(offset, prefix));
                byte[] nameBytes = central.AsSpan(46, nameLength).ToArray();
                ushort flags = U16(central, 8), method = U16(central, 10);
                if (!nameBytes.AsSpan().SequenceEqual(local.AsSpan(30, localName)) ||
                    U16(local, 6) != flags || U16(local, 8) != method || U32(central, 16) != item.Crc ||
                    U32(central, 20) != item.PackedSize || U32(central, 24) != item.Size ||
                    ((flags & 8) == 0 && (U32(local, 14) != item.Crc || U32(local, 18) != item.PackedSize || U32(local,
                        22) != item.Size)))
                    Issue("directory-consistency", item.Name + ": local/central metadata mismatch.");
                if ((flags & ~(0x0800 | 0x000E)) != 0 || method is not (0 or 8) || U16(central, 34) != 0)
                    Issue("unsupported-member", item.Name + ": unsupported flags, compression or volume.");
                uint? hash = Encrypted && hashes.TryGetValue(offset, out uint h) ? h : null;
                if (Encrypted && hash != DiPackageWriter.HashBytes(nameBytes))
                    Issue("name-hash", item.Name + ": MurmurHash3 of raw name bytes differs from index.");
                string? md5 = InspectExtras(central.AsSpan(46 + nameLength, extra), item.Name);
                string? localMd5 = InspectExtras(local.AsSpan(30 + localName, localExtra), item.Name);
                if (localMd5 != null && md5 != null && localMd5 != md5)
                    Issue("md5-extra", item.Name +
                    ": local/central MD5 differs.");
                md5 ??= localMd5;
                members.Add(new(
                        item,
                        offset,
                        payload,
                        end,
                        DirectoryOffset + at,
                        hash,
                        nameBytes,
                        local,
                        central,
                        md5,
                        flags,
                        method
                    ));
                at += size;
            }
            if (at != directory.Length)
                Issue("directory-tail", "Unexpected bytes after central records.");
            long previousEnd = Encrypted ? 8L + count * 8L : 0;
            foreach (var member in members.OrderBy(m => m.LocalOffset))
            {
                if (member.LocalOffset < previousEnd)
                    Issue("member-overlap", member.Item.Name +
                    ": local spans overlap.");
                previousEnd = member.LocalEnd;
            }
            foreach (var duplicate in members.GroupBy(m => m.Item.Name, StringComparer.OrdinalIgnoreCase).Where(g =>
                g.Count() > 1))
                Issue("duplicate-name", duplicate.Key + ": duplicate member name.");
            Members = members.AsReadOnly();
        }
        catch { source.Dispose(); Archive.Dispose(); throw; }
    }

    private (long Offset, byte[] Bytes) FindEnd()
    {
        if (Encrypted)
        {
            if (Length < 22)
                throw new InvalidDataException("Missing encrypted EOCD.");
            byte[] end = Decode(Raw(Length - 22, 22));
            if (U32(end, 0) != 0x06054B50 || U16(end,
                20) != 0)
                throw new InvalidDataException("Unsupported encrypted EOCD.");
            return (Length - 22, end);
        }
        int length = (int)Math.Min(Length, 65557);
        long start = Length - length;
        byte[] tail = Raw(start, length);
        for (int i = tail.Length - 22; i >= 0; i--)
            if (U32(tail, i) == 0x06054B50 && i + 22 + U16(tail, i + 20) == tail.Length)
                return (start + i, tail[i..]);
        throw new InvalidDataException("ZIP end-of-central-directory not found.");
    }

    private string? InspectExtras(ReadOnlySpan<byte> bytes, string name)
    {
        string? md5 = null;
        for (int at = 0; at < bytes.Length;)
        {
            if (bytes.Length - at < 4)
            {
                Issue("extra", name + ": truncated extra field.");
                break;
            }
            ushort id = U16(bytes, at), size = U16(bytes, at + 2);
            if (size > bytes.Length - at - 4)
            {
                Issue("extra", name + ": extra field exceeds record.");
                break;
            }
            if (id == 1)
                Issue("zip64", name + ": ZIP64 extra requires a separate writer.");
            if (id == 0x464B && size == 19 && bytes.Slice(at + 4, 3).SequenceEqual("MD5"u8))
                md5 = Convert.ToHexString(bytes.Slice(at + 7, 16));
            at += 4 + size;
        }
        return md5;
    }

    private void Issue(string code, string message) => structureIssues.Add(new(code, message));
    public byte[] Raw(long offset, int count)
    {
        if (offset < 0 || count < 0 ||
            offset > Length - count)
            throw new InvalidDataException("Archive range is outside the file.");
        var bytes = new byte[count];
        lock (io)
        {
            source.Position = offset;
            source.ReadExactly(bytes);
        }
        return bytes;
    }
    internal void CopyRaw(Stream destination, long offset, long count)
    {
        if (offset < 0 || count < 0 ||
            offset > Length - count)
            throw new InvalidDataException("Archive range is outside the file.");
        byte[] buffer = new byte[128 * 1024];
        lock (io)
        {
            source.Position = offset;
            while (count > 0)
            {
                int n = (int)Math.Min(count, buffer.Length);
                source.ReadExactly(buffer.AsSpan(0, n));
                destination.Write(buffer, 0, n);
                count -= n;
            }
        }
    }
    internal byte[] Decode(byte[] bytes, long position = 0) =>
        Encrypted ? ArchiveEncryption.Transform(bytes, Profile, position) : bytes;
    public byte[] Read(NativeArchiveMember member) => Archive.Read(member.Item);
    public byte[] ReadPacked(NativeArchiveMember member)
    {
        byte[] bytes = Raw(member.PayloadOffset, checked((int)member.Item.PackedSize));
        if (Encrypted)
            ArchiveEncryption.TransformInPlace(bytes.AsSpan(0, (int)member.EncryptedLength), Profile,
            member.LocalHeader.Length);
        return bytes;
    }
    public ArchiveValidationReport Validate()
    {
        var issues = new List<ArchiveValidationIssue>(structureIssues);
        int checkedMembers = 0;
        foreach (var member in Members)
        {
            try
            {
                byte[] bytes = Read(member);
                if (member.Md5 != null && !Convert.ToHexString(MD5.HashData(bytes)).Equals(member.Md5,
                    StringComparison.OrdinalIgnoreCase))
                    issues.Add(new("md5", member.Item.Name + ": MD5 mismatch."));
                checkedMembers++;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException or ArgumentException)
            {
                issues.Add(new("payload", member.Item.Name + ": " + ex.Message));
            }
        }
        return new(Profile.ToString(), Members.Count, checkedMembers, issues,
            [
                "ZIP32 only; unknown extra fields are retained but their semantics are not validated.",
                "Validation does not establish in-game asset compatibility."
            ], Members.Count(m => m.Md5 != null));
    }
    public IReadOnlyList<ArchiveField> Fields(NativeArchiveMember? member)
    {
        var fields = new List<ArchiveField>
        {
            new("Raw signature", 0, 4, Convert.ToHexString(RawSignature)),
            new("Decoded signature", 0, 4, Convert.ToHexString(DecodedSignature)),
            new("EOCD signature", EndOffset, 4, "PK 05 06"),
            new("EOCD member count", EndOffset + 10, 2, Members.Count.ToString()),
            new("Central directory size", EndOffset + 12, 4, (EndOffset - DirectoryOffset).ToString()),
            new("Central directory offset", EndOffset + 16, 4, DirectoryOffset.ToString()),
            new("EOCD comment length / tail", EndOffset + 20, 2, U16(EndRecord, 20).ToString()),
        };
        if (Encrypted)
        {
            fields.Add(new("Index member count", 4, 4, Members.Count.ToString()));
            byte[] index = Decode(Raw(0, checked(8 + Members.Count * 8)));
            for (int i = 0; i < Members.Count; i++)
            {
                if (member != null && U32(index, 12 + i * 8) != member.LocalOffset)
                    continue;
                fields.Add(new($"Index [{i}] hash", 8 + i * 8L, 4, $"0x{U32(index, 8 + i * 8):X8}"));
                fields.Add(new($"Index [{i}] local offset", 12 + i * 8L, 4, U32(index, 12 + i * 8).ToString()));
            }
        }
        if (member != null)
        {
            long l = member.LocalOffset, c = member.DirectoryOffset;
            fields.AddRange([
                new("Local header signature", l, 4, "PK 03 04"),
                new("Local flags", l + 6, 2, $"0x{member.Flags:X4}"),
                new("Local method", l + 8, 2, member.Method.ToString()),
                new("Local CRC32", l + 14, 4, $"{member.Item.Crc:X8}"),
                new("Local packed size", l + 18, 4, member.Item.PackedSize.ToString()),
                new("Local unpacked size", l + 22, 4, member.Item.Size.ToString()),
                new("Local filename", l + 30, U16(member.LocalHeader, 26), member.Item.Name),
                new(
                    "Local extras",
                    l + 30 + U16(member.LocalHeader, 26),
                    U16(member.LocalHeader, 28),
                    "Raw extra fields"
                ),
                new(
                    "Encrypted payload range",
                    member.PayloadOffset,
                    Encrypted ? (int)member.EncryptedLength : 0,
                    Encrypted ? (member.Item.Name.EndsWith(".dct",
                        StringComparison.OrdinalIgnoreCase) ? "Full DCT payload" : "Up to 512 bytes") : "None"
                ),
                new("Central record", c, member.CentralRecord.Length, "PK 01 02"),
                new("Central flags", c + 8, 2, $"0x{member.Flags:X4}"),
                new("Central method", c + 10, 2, member.Method.ToString()),
                new("Central CRC32", c + 16, 4, $"{member.Item.Crc:X8}"),
                new("Central packed size", c + 20, 4, member.Item.PackedSize.ToString()),
                new("Central unpacked size", c + 24, 4, member.Item.Size.ToString()),
                new("Central local offset", c + 42, 4, l.ToString()),
                new(
                    "Central extras",
                    c + 46 + U16(member.CentralRecord, 28),
                    U16(member.CentralRecord, 30),
                    member.Md5 ?? "Unknown or absent MD5"
                )
            ]);
            int localExtra = 30 + U16(member.LocalHeader, 26);
            int centralExtra = 46 + U16(member.CentralRecord, 28);
            AddExtraFields(fields, member.LocalHeader.AsSpan(localExtra), l + localExtra, "Local");
            AddExtraFields(
                fields,
                member.CentralRecord.AsSpan(centralExtra, U16(member.CentralRecord, 30)),
                c + centralExtra,
                "Central"
            );
        }
        return fields;
    }

    private static void AddExtraFields(List<ArchiveField> fields, ReadOnlySpan<byte> extra, long start, string scope)
    {
        for (int at = 0; at <= extra.Length - 4;)
        {
            ushort id = U16(extra, at), size = U16(extra, at + 2);
            if (size > extra.Length - at - 4)
                break;
            bool md5 = id == 0x464B && size == 19 && extra.Slice(at + 4, 3).SequenceEqual("MD5"u8);
            fields.Add(new(
                    $"{scope} extra 0x{id:X4}",
                    start + at,
                    size + 4,
                    md5 ? "KF / MD5" : "Uninterpreted extra field; preserved"
                ));
            if (md5)
                fields.Add(new($"{scope} MD5 value", start + at + 7, 16, Convert.ToHexString(extra.Slice(at + 7,
                16))));
            at += 4 + size;
        }
    }

    public byte[] DecodedRange(ArchiveField field)
    {
        int count = Math.Min(field.Length, 4096);
        byte[] bytes = Raw(field.Offset, count);
        if (!Encrypted || count == 0)
            return bytes;
        if (field.Offset >= EndOffset)
            return Decode(bytes, field.Offset - EndOffset);
        if (field.Offset >= DirectoryOffset)
            return Decode(bytes, 22 + field.Offset - DirectoryOffset);
        var member = Members.FirstOrDefault(m => field.Offset >= m.LocalOffset && field.Offset < m.LocalEnd);
        if (member == null)
            return Decode(bytes, field.Offset);
        long encryptedEnd = member.PayloadOffset + member.EncryptedLength;
        int encrypted = (int)Math.Clamp(encryptedEnd - field.Offset, 0, count);
        ArchiveEncryption.TransformInPlace(bytes.AsSpan(0, encrypted), Profile, field.Offset - member.LocalOffset);
        return bytes;
    }

    internal static ushort U16(ReadOnlySpan<byte> data, int at) => BinaryPrimitives.ReadUInt16LittleEndian(data[at..]);
    internal static uint U32(ReadOnlySpan<byte> data, int at) => BinaryPrimitives.ReadUInt32LittleEndian(data[at..]);
    internal static void W16(Span<byte> data, int at, ushort value) =>
        BinaryPrimitives.WriteUInt16LittleEndian(data[at..], value);
    internal static void W32(Span<byte> data, int at, uint value) =>
        BinaryPrimitives.WriteUInt32LittleEndian(data[at..], value);
    public void Dispose()
    {
        source.Dispose();
        Archive.Dispose();
    }
}
