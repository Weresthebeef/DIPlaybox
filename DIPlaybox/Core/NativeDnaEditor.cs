namespace DIPlaybox.Core;

public static class NativeDnaEditor
{
    // Static reconstruction and a data-only compiler; no Lua VM or external tools.
    public static byte[] Edit(byte[] raw, IReadOnlyDictionary<string, string> fields)
        => fields.Count == 0 ? raw : LuaDecoder.RewriteLiteralStrings(raw, fields);
}
