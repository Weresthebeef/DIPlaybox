using System.Text;
using System.Buffers.Binary;

namespace DIPlaybox.Core;

internal sealed class MeridianDocument
{
    internal sealed record Row(int Index, string Kind, string Name, string Details, int Offset, bool Locator)
    {
        public override string ToString() => $"{Index:D4}  {Kind}   {Name}";
    }
    public List<Row> Rows { get; } = new();
    public Dictionary<string, int> Cues { get; } = new(StringComparer.Ordinal);
    readonly byte[] original;
    readonly int tree;
    readonly Dictionary<string, int> names = new();
    readonly Dictionary<Row, string> changes = new();
    static readonly UTF8Encoding Utf = new(false, true);
    public bool Dirty => changes.Count != 0;
    public string Value(Row row) => changes.GetValueOrDefault(row, row.Name);

    public MeridianDocument(byte[] data)
    {
        var graph = new OctDocument(data, meridian: true);
        if (graph.BigEndian || graph.Records.Count != BitConverter.ToInt32(data, 20))
            throw new InvalidDataException("Expected a PC Meridian graph with a valid record count.");
        original = data;
        tree = 60 + BitConverter.ToInt32(data, 12);
        var nodes = new List<List<OctRecord>>();
        int depth = -1;
        foreach (var r in graph.Records)
        {
            if (r.Depth <= depth)
                depth = -1;
            if (r.Name == "MNode")
            {
                nodes.Add(new());
                depth = r.Depth;
            }
            else if (depth >= 0 && r.Depth == depth + 1)
                nodes[^1].Add(r);
        }
        if (nodes.Count == 0)
            throw new InvalidDataException("No Meridian nodes found.");
        for (int p = 60, i = 0; p < tree; i++)
        {
            int end = Array.IndexOf(data, (byte)0, p);
            names.TryAdd(Encoding.UTF8.GetString(data, p, end - p), i);
            p = end + 1;
        }
        static string Kind(List<OctRecord> node) => node.Find(x => x.Name == "Type")?.Label ?? "?";
        var roots = nodes.Where(x => Kind(x) == "NameSpaceBegin").ToArray();
        var root = roots.Length == 1 ? roots[0] : new List<OctRecord>();
        var values = root.Find(x => x.Name == "ParameterValues" && x.Width == 1);
        var strings = root.Find(x => x.Name == "ParameterStrings" && x.Width == 1);
        foreach (var n in nodes)
        {
            string kind = Kind(n);
            var loc = n.Find(x => x.Name == "BoundObjectName" && x.Type == 11);
            bool locator = kind == "LocatorNode" && loc != null;
            string name = loc?.Label ?? n.Find(x => x.Name == "Name")?.Label ?? "";
            int offset = locator ? loc!.Offset + 4 : -1;
            var desc = n.Find(x => x.Name == "Mer_ParameterDescription" && x.Width == 1);
            var start = n.Find(x => x.Name == "Mer_ParametersOffset" && x.Type is 27 or 283 or 539 or 795);
            if (kind == "SoundDialog" && values != null && strings != null && desc != null && start != null &&
                desc.Count >= 22 && data[desc.ValueOffset + 13] == 3)
            {
                long pos = BitConverter.ToUInt32(data, desc.ValueOffset + 18);
                for (int i = 0; i < start.Width; i++)
                    pos += (long)data[start.ValueOffset + i] << (8 * i);
                if (pos <= values.Count - 4)
                {
                    int slot = values.ValueOffset + (int)pos;
                    int id = BitConverter.ToInt32(data, slot);
                    if (id >= 0 && id < strings.Count && (id == 0 || data[strings.ValueOffset + id - 1] == 0))
                    {
                        int p = strings.ValueOffset + id, end = Array.IndexOf(data, (byte)0, p, strings.Count - id);
                        if (end > p)
                        {
                            name = Encoding.UTF8.GetString(data, p, end - p);
                            Cues.TryAdd(name, id);
                            offset = slot;
                        }
                    }
                }
            }
            Rows.Add(new(Rows.Count, kind, name, string.Join(Environment.NewLine, n.Select(x =>
                $"{x.Name}  [0x{x.Type:X}]  " + (x.Label != "" ? x.Label : x.Count is > 0 and <= 8 ? graph.Values(x) : $"{x.Count} values"))), offset, locator));
        }
    }

    public void Set(Row row, string value)
    {
        if (row.Offset < 0 || !Rows.Contains(row) || string.IsNullOrWhiteSpace(value) || value.Contains('\0') ||
           (!row.Locator && !Cues.ContainsKey(value)))
            throw new InvalidDataException("Invalid Meridian reference.");
        if (value == row.Name)
            changes.Remove(row);
        else
            changes[row] = value;
    }

    public byte[] Export()
    {
        var b = (byte[])original.Clone();
        var ids = new Dictionary<string, int>(names);
        int next = original.AsSpan(60, tree - 60).Count((byte)0);
        using var extra = new MemoryStream();
        foreach (var (row, value) in changes)
        {
            if (!row.Locator)
                BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(row.Offset), Cues[value]);
            else
            {
                if (!ids.TryGetValue(value, out int id))
                {
                    if (next >= 65535 || b.Length + extra.Length + Utf.GetByteCount(value) + 1 > OctDocument.MaxBytes)
                        throw new InvalidDataException("Meridian string table limit reached.");
                    ids[value] = id = next++;
                    extra.Write(Utf.GetBytes(value));
                    extra.WriteByte(0);
                }
                BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(row.Offset), (ushort)id);
            }
        }
        if (extra.Length > 0)
        {
            BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(12), tree - 60 + (int)extra.Length);
            b = [.. b.AsSpan(0, tree), .. extra.ToArray(), .. b.AsSpan(tree)];
        }
        var check = new MeridianDocument(b);
        if (check.Rows.Count != Rows.Count || Rows.Any(r => check.Rows[r.Index].Name != Value(r)))
            throw new InvalidDataException("Reopen verification failed. Check shared references.");
        return b;
    }
}
