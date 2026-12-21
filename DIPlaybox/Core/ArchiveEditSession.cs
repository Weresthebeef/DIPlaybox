using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using static DIPlaybox.Core.NativeArchiveDocument;

namespace DIPlaybox.Core;

public sealed record ArchiveEditEntry(Guid Id, string Name, NativeArchiveMember? Original, string? ReplacementPath)
{
    public bool Changed => Original == null || ReplacementPath != null || Name != Original.Item.Name;
    public long Size => ReplacementPath != null ? new FileInfo(ReplacementPath).Length : Original?.Item.Size ?? 0;
}

public sealed record ArchiveSaveResult(string Destination, string? Backup, ArchiveValidationReport Validation);
/// <summary>Staged member edits with immutable temporary payloads and reversible snapshots.</summary>
public sealed class ArchiveEditSession : IDisposable
{
    private const int MaxMemberBytes = 512 * 1024 * 1024;
    private readonly string workspace = Path.Combine(Path.GetTempPath(), "DIPlayboxArchive-" +
        Guid.NewGuid().ToString("N"));
    private readonly List<string> stagedFiles = [];
    private readonly record struct State(ArchiveEditEntry[] Entries, bool Rebuild);
    private readonly State initial;
    private State state;
    private readonly Stack<State> undo = new(), redo = new();
    public NativeArchiveDocument Document
    {
        get;
    }
    public IReadOnlyList<ArchiveEditEntry> Entries => Array.AsReadOnly(state.Entries);
    public bool CanUndo => undo.Count > 0;
    public bool CanRedo => redo.Count > 0;
    public bool Dirty => state.Rebuild || !state.Entries.SequenceEqual(initial.Entries);
    public bool CanWrite => Document.CanWrite;

    public ArchiveEditSession(NativeArchiveDocument document)
    {
        Document = document;
        initial = new(
            document.Members.Select(m => new ArchiveEditEntry(Guid.NewGuid(), m.Item.Name, m, null)).ToArray(),
            false
        );
        state = initial;
    }

    private void RequireWrite()
    {
        if (!CanWrite)
            throw new InvalidOperationException("This archive profile or structure is read-only.");
    }

    private void Apply(ArchiveEditEntry[] entries, bool rebuild = false)
    {
        RequireWrite();
        if (entries.Length >= ushort.MaxValue)
            throw new InvalidDataException("ZIP32 entry limit reached.");
        if (entries.GroupBy(e => e.Name, StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1))
            throw new InvalidDataException("Duplicate member names are not writable.");
        undo.Push(state);
        state = new(entries, rebuild || state.Rebuild);
        redo.Clear();
    }

    private ArchiveEditEntry Find(Guid id) => state.Entries.Single(e => e.Id == id);
    private string SafeName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.StartsWith('/') || name.Contains('\\') || name.Contains(':') ||
            name.Contains('\0') || name.Split('/').Any(x => x is "." or ".."))
            throw new InvalidDataException("Invalid archive member path.");
        if (Document.Encrypted && name.Any(c => c > 255))
            throw new InvalidDataException("Indexed member names must be representable in Latin-1.");
        if ((Document.Encrypted ? Encoding.Latin1.GetByteCount(name) : Encoding.UTF8.GetByteCount(name)) > ushort.MaxValue)
            throw new InvalidDataException("Member name too long.");
        return name;
    }

    private string Stage(string path)
    {
        if (new FileInfo(path).Length > MaxMemberBytes)
            throw new InvalidDataException("Member exceeds 512 MiB limit.");
        Directory.CreateDirectory(workspace);
        string destination = Path.Combine(workspace, Guid.NewGuid().ToString("N"));
        File.Copy(path, destination);
        stagedFiles.Add(destination);
        return destination;
    }

    public void Replace(Guid id, string path)
    {
        RequireWrite();
        var entry = Find(id);
        if (entry.Name.EndsWith('/'))
            throw new InvalidDataException("Cannot replace a folder with file data.");
        string replacement = Stage(path);
        Apply(state.Entries.Select(e => e.Id == id ? e with { ReplacementPath = replacement } : e).ToArray());
    }

    public void Replace(Guid id, byte[] bytes)
    {
        RequireWrite();
        var entry = Find(id);
        if (entry.Name.EndsWith('/') || bytes.Length > MaxMemberBytes)
            throw new InvalidDataException("Invalid replacement.");
        Directory.CreateDirectory(workspace);
        string path = Path.Combine(workspace, Guid.NewGuid().ToString("N"));
        File.WriteAllBytes(path, bytes);
        stagedFiles.Add(path);
        Apply(state.Entries.Select(e => e.Id == id ? e with { ReplacementPath = path } : e).ToArray());
    }

    public void Add(string name, string path)
    {
        RequireWrite();
        name = SafeName(name);
        if (name.EndsWith('/'))
            throw new InvalidDataException("Enter a file path.");
        if (state.Entries.Any(e => e.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("Member already exists.");
        Apply([.. state.Entries, new(Guid.NewGuid(), name, null, Stage(path))]);
    }

    public void Remove(Guid id)
    {
        RequireWrite();
        Find(id);
        Apply(state.Entries.Where(e => e.Id != id).ToArray());
    }

    public void Rename(Guid id, string name)
    {
        RequireWrite();
        var entry = Find(id);
        name = SafeName(name);
        if (entry.Name.EndsWith('/') != name.EndsWith('/'))
            throw new InvalidDataException("A folder must remain a folder.");
        Apply(state.Entries.Select(e => e.Id == id ? e with { Name = name } : e).ToArray());
    }

    public void RebuildIndex()
    {
        if (!Document.Encrypted)
            throw new InvalidOperationException("Ordinary ZIP has no DI hash index.");
        Apply(state.Entries, true);
    }

    public void Undo()
    {
        if (!CanUndo)
            return;
        redo.Push(state);
        state = undo.Pop();
    }

    public void Redo()
    {
        if (!CanRedo)
            return;
        undo.Push(state);
        state = redo.Pop();
    }

    public void CancelAll()
    {
        state = initial;
        undo.Clear();
        redo.Clear();
    }

    public byte[] Read(ArchiveEditEntry entry) =>
        entry.ReplacementPath == null ? Document.Read(entry.Original!) : File.ReadAllBytes(entry.ReplacementPath);
    public void Extract(IEnumerable<ArchiveEditEntry> entries, string folder)
    {
        string root = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        foreach (var entry in entries)
        {
            string name = SafeName(entry.Name);
            string path = Path.GetFullPath(Path.Combine(root, name.Replace('/', Path.DirectorySeparatorChar)));
            if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Unsafe extraction path.");
            if (name.EndsWith('/'))
                Directory.CreateDirectory(path);
            else
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path, Read(entry));
            }
        }
    }

    public ArchiveSaveResult SaveAs(string destination)
    {
        RequireWrite();
        string path = Path.GetFullPath(destination);
        if (path.Equals(Document.PathName, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Choose a separate archive copy.");
        var before = Document.Validate();
        if (!before.Valid)
            throw new InvalidDataException("Original archive failed validation. " + before.Issues[0].Message);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = Path.Combine(Path.GetDirectoryName(path)!, ".di-archive-" + Guid.NewGuid().ToString("N") +
            ".tmp");
        string? backup = null;
        try
        {
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
            {
                if (!Dirty)
                    Document.CopyRaw(output, 0, Document.Length);
                else
                    WriteArchive(output);
                output.Flush(true);
            }

            ArchiveValidationReport validation;
            using (var reopened = new NativeArchiveDocument(temporary))
            {
                validation = reopened.Validate();
                if (!validation.Valid)
                    throw new InvalidDataException("Rebuilt archive failed validation. " +
                        validation.Issues[0].Message);
                if (reopened.Profile != Document.Profile || !reopened.Members.Select(m => m.Item.Name).OrderBy(x => x,
                    StringComparer.Ordinal).SequenceEqual(state.Entries.Select(e => e.Name).OrderBy(x => x,
                    StringComparer.Ordinal)))
                    throw new InvalidDataException("Rebuilt archive profile or member names differ.");
                foreach (var entry in state.Entries.Where(e => e.Changed))
                {
                    var actual = reopened.Members.Single(m => m.Item.Name == entry.Name);
                    if (!reopened.Read(actual).AsSpan().SequenceEqual(Read(entry)))
                        throw new InvalidDataException("Replacement byte readback failed: " + entry.Name);
                }
            }

            if (File.Exists(path))
            {
                backup = path + ".backup-" + Guid.NewGuid().ToString("N");
                File.Replace(temporary, path, backup);
            }
            else
                File.Move(temporary, path);
            return new(path, backup, validation);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }

    private void WriteArchive(FileStream output)
    {
        bool encrypted = Document.Encrypted;
        int count = state.Entries.Length;
        if (encrypted)
        {
            output.SetLength(8 + count * 8);
            output.Position = output.Length;
        }

        var originals = Document.Members.OrderBy(m => m.LocalOffset).ToArray();
        long originalIndexEnd = encrypted ? 8L + Document.Members.Count * 8 : 0;
        if (originals.Length > 0 && originals[0].LocalOffset > originalIndexEnd)
            Document.CopyRaw(output, originalIndexEnd, originals[0].LocalOffset - originalIndexEnd);
        var stops = originals.Select((m, i) => (m.LocalOffset, End: i + 1 < originals.Length ? originals[i +
            1].LocalOffset : Document.DirectoryOffset)).ToDictionary(x => x.LocalOffset, x => x.End);
        var written = new Dictionary<Guid, (byte[] Central, uint Offset, uint Hash)>();
        foreach (var entry in state.Entries.OrderBy(e => e.Original?.LocalOffset ?? long.MaxValue))
        {
            uint offset = checked((uint)output.Position);
            byte[] central, rawName;
            if (!entry.Changed)
            {
                var original = entry.Original!;
                Document.CopyRaw(output, original.LocalOffset, stops[original.LocalOffset] - original.LocalOffset);
                central = (byte[])original.CentralRecord.Clone();
                rawName = original.NameBytes;
                W32(central, 42, offset);
            }
            else
                (central, rawName) = WriteChanged(output, entry, offset);
            written.Add(entry.Id, (central, offset, DiPackageWriter.HashBytes(rawName)));
        }

        uint centralAt = checked((uint)output.Position);
        using var directory = new MemoryStream();
        foreach (var entry in state.Entries)
            directory.Write(written[entry.Id].Central);
        byte[] bytes = directory.ToArray();
        output.Write(encrypted ? ArchiveEncryption.Transform(bytes, Document.Profile, 22) : bytes);
        byte[] end = (byte[])Document.EndRecord.Clone();
        W16(end, 8, (ushort)count);
        W16(end, 10, (ushort)count);
        W32(end, 12, checked((uint)bytes.Length));
        W32(end, 16, centralAt);
        output.Write(encrypted ? ArchiveEncryption.Transform(end, Document.Profile) : end);
        if (encrypted)
        {
            using var index = new MemoryStream();
            using var writer = new BinaryWriter(index);
            writer.Write(0xFFFF4B50u);
            writer.Write((uint)count);
            var ordered = written.Values.OrderBy(x => x.Hash).ToArray();
            if (ordered.Select(x => x.Hash).Distinct().Count() != count)
                throw new InvalidDataException("MurmurHash3 collision.");
            foreach (var row in ordered)
            {
                writer.Write(row.Hash);
                writer.Write(row.Offset);
            }

            output.Position = 0;
            output.Write(ArchiveEncryption.Transform(index.ToArray(), Document.Profile));
        }
    }

    private (byte[] Central, byte[] Name) WriteChanged(Stream output, ArchiveEditEntry entry, uint offset)
    {
        var original = entry.Original;
        bool encrypted = Document.Encrypted;
        bool rename = original == null || entry.Name != original.Item.Name;
        byte[] name =
            rename ? (encrypted ? Encoding.Latin1 : Encoding.UTF8).GetBytes(SafeName(entry.Name)) : original!.NameBytes;
        byte[] unpacked = Read(entry);
        ushort method = original?.Method ?? 8;
        byte[] packed;
        if (entry.ReplacementPath == null)
            packed = Document.ReadPacked(original!);
        else if (method == 0)
            packed = unpacked;
        else
        {
            using var compressed = new MemoryStream();
            using (var deflate = new DeflateStream(compressed, CompressionLevel.SmallestSize, true))
                deflate.Write(unpacked);
            packed = compressed.ToArray();
        }

        uint crc = ArchiveService.Crc32(unpacked);
        byte[] md5 = MD5.HashData(unpacked);
        byte[] local = original?.LocalHeader[..30] ?? new byte[30];
        byte[] central = original?.CentralRecord[..46] ?? new byte[46];
        byte[] localExtra = original == null ? [] : original.LocalHeader[(30 + U16(original.LocalHeader, 26))..];
        int centralExtraAt = original == null ? 0 : 46 + U16(original.CentralRecord, 28);
        byte[] extras = original == null ? [] : original.CentralRecord.AsSpan(centralExtraAt,
            U16(original.CentralRecord, 30)).ToArray();
        byte[] comment = original == null ? [] : original.CentralRecord[(centralExtraAt + extras.Length)..];
        localExtra = UpdateExtras(localExtra, md5, rename, false);
        extras = UpdateExtras(extras, md5, rename, encrypted && original == null);
        ushort flags = (ushort)((original?.Flags ?? 0) & ~8);
        if (rename && !encrypted)
            flags |= 0x800;
        W32(local, 0, 0x04034B50);
        W32(central, 0, 0x02014B50);
        if (original == null)
        {
            W16(local, 4, 20);
            W16(central, 4, 20);
            W16(central, 6, 20);
            W32(local, 10, 0x742FA1C3);
            W32(central, 12, 0x742FA1C3);
        }

        W16(local, 6, flags);
        W16(central, 8, flags);
        W16(local, 8, method);
        W16(central, 10, method);
        W32(local, 14, crc);
        W32(central, 16, crc);
        W32(local, 18, (uint)packed.Length);
        W32(central, 20, (uint)packed.Length);
        W32(local, 22, (uint)unpacked.Length);
        W32(central, 24, (uint)unpacked.Length);
        W16(local, 26, (ushort)name.Length);
        W16(central, 28, (ushort)name.Length);
        W16(local, 28, checked((ushort)localExtra.Length));
        W16(central, 30, checked((ushort)extras.Length));
        W32(central, 42, offset);
        byte[] prefix = [.. local, .. name, .. localExtra];
        if (encrypted)
        {
            int length = ArchiveEncryption.EncryptedPayloadLength(entry.Name, packed.Length);
            ArchiveEncryption.TransformInPlace(packed.AsSpan(0, length), Document.Profile, prefix.Length);
            ArchiveEncryption.TransformInPlace(prefix, Document.Profile);
        }

        output.Write(prefix);
        output.Write(packed);
        return ([.. central, .. name, .. extras, .. comment], name);
    }

    private static byte[] UpdateExtras(byte[] extra, byte[] md5, bool rename, bool addMd5)
    {
        var result = (byte[])extra.Clone();
        for (int at = 0; at < result.Length;)
        {
            if (result.Length - at < 4)
                throw new InvalidDataException("Invalid extra field.");
            ushort id = U16(result, at), size = U16(result, at + 2);
            if (size > result.Length - at - 4)
                throw new InvalidDataException("Invalid extra size.");
            if (rename && id == 0x7075)
                throw new NotSupportedException("Unicode path extra requires a specialized renamer.");
            if (id == 0x464B && size == 19 && result.AsSpan(at + 4, 3).SequenceEqual("MD5"u8))
            {
                md5.CopyTo(result, at + 7);
                addMd5 = false;
            }

            at += 4 + size;
        }

        return addMd5 ? [.. result, 0x4B, 0x46, 19, 0, 0x4D, 0x44, 0x35, .. md5] : result;
    }

    public void Dispose()
    {
        try
        {
            foreach (string path in stagedFiles)
                if (File.Exists(path))
                    File.Delete(path);
            if (Directory.Exists(workspace))
                Directory.Delete(workspace);
        }
        finally
        {
            Document.Dispose();
        }
    }
}
