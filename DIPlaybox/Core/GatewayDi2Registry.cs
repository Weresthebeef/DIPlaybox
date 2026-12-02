namespace DIPlaybox.Core;

/// <summary>
/// Conservative Gateway field browser. Pairs adjacent typed key/value constants
/// only within the same decoded record-IV run. No Lua code is executed.
/// Fields are display-only; edits are applied through the bytecode string editor.
/// </summary>
public static class GatewayDi2Registry
{
    private static readonly HashSet<string> Fields = new(StringComparer.Ordinal)
    {
        "id", "sku", "version", "keysum", "name", "displayName",
        "type", "playset", "parentId", "TagType", "object", "cluster",
        "blocks", "track", "audio"
    };

    public sealed record Row(int Group, int RecordIv, string? Id, string? InternalName,
        string? DisplayName, string? Type, IReadOnlyDictionary<string, string> Properties,
        int? DisplayNameConstantOffset);

    public static IReadOnlyList<Row> Extract(
        IReadOnlyList<Lua51StringEditor.Entry> entries,
        IReadOnlyDictionary<int, GatewayDi2Codec.Value> decoded)
    {
        var records = new List<Row>();
        Dictionary<string, string> values = new(StringComparer.Ordinal);
        int? displayConstant = null;
        int currentIv = -1, group = 0;
        bool pendingKey = false;
        string key = "";

        void Flush()
        {
            if (values.Count > 0 && (values.ContainsKey("id") ||
                values.ContainsKey("name") || values.ContainsKey("displayName")))
            {
                records.Add(new Row(group, currentIv,
                    values.GetValueOrDefault("id"),
                    values.GetValueOrDefault("name"),
                    values.GetValueOrDefault("displayName"),
                    values.GetValueOrDefault("type"),
                    new Dictionary<string, string>(values, StringComparer.Ordinal),
                    displayConstant));
            }
            values.Clear(); displayConstant = null; pendingKey = false;
        }

        foreach (var entry in entries)
        {
            if (!decoded.TryGetValue(entry.ConstantOffset, out var value))
            {
                // Ignore original unencrypted _G and unmatched constants,
                // but prevent pairing across uncertain records.
                if (currentIv >= 0) pendingKey = false;
                continue;
            }
            if (value.Record != currentIv)
            {
                Flush();
                currentIv = value.Record;
                group++;
            }

            string text = value.Display;
            if (pendingKey)
            {
                // A repeated key name can occur where an earlier value could
                // not be decoded. Never interpret it as the previous value.
                if (value.Type == 2 && Fields.Contains(text))
                {
                    key = text; continue;
                }
                values[key] = text;
                if (key == "displayName") displayConstant = entry.ConstantOffset;
                pendingKey = false;
            }
            else if (value.Type == 2 && Fields.Contains(text))
            {
                key = text; pendingKey = true;
            }
        }
        Flush();
        return records;
    }
}
