using System.Globalization;
using System.Text;

namespace DIPlaybox.Core;

/// <summary>
/// Reconstructs literal Gateway records by following actual Lua 5.1
/// LOADK / NEWTABLE / SETTABLE register operations. Does not execute Lua.
/// Any unsupported instruction fails closed, never guesses field adjacency.
/// </summary>
public static class GatewayDi2Registry
{
    public sealed record Row(int Group, int RecordIv, string? Id, string? InternalName,
        string? DisplayName, string? Type, IReadOnlyDictionary<string, string> Properties,
        int? DisplayNameConstantOffset);

    private sealed record Constant(object? Value, int? Offset, int? Iv);
    private sealed class Table
    {
        public int CreatedAt
        {
            get; init;
        }
        public readonly Dictionary<string, Constant> Fields = new(StringComparer.Ordinal);
    }

    private sealed class Reader
    {
        private readonly byte[] bytes;
        private readonly IReadOnlyDictionary<int, GatewayDi2Codec.Value> decoded;
        private readonly Dictionary<int, Lua51StringEditor.Entry> strings;
        private readonly bool little;
        private readonly int sizeT, numberSize;
        private int pos;

        public Reader(byte[] bytes, IReadOnlyDictionary<int, GatewayDi2Codec.Value> decoded)
        {
            this.bytes = bytes;
            this.decoded = decoded;
            // Validate all nested prototypes and the trailing-data convention.
            var checkedStrings = Lua51StringEditor.Inspect(bytes);
            strings = checkedStrings.ToDictionary(x => x.ConstantOffset);
            little = bytes[6] == 1;
            sizeT = bytes[8];
            numberSize = bytes[10];
            pos = 12;
        }
        private ulong Unsigned(int count)
        {
            if (count < 1 || pos > bytes.Length - count)
                throw new InvalidDataException("Truncated Lua bytecode.");
            ulong v = 0;
            for (int i = 0; i < count; i++)
                v = (v << 8) | bytes[pos + (little ? count - i - 1 : i)];
            pos += count;
            return v;
        }
        private int Count()
        {
            ulong value = Unsigned(4);
            if (value > 1_000_000)
                throw new InvalidDataException("Unreasonable Lua table count.");
            return (int)value;
        }
        private void Skip(long count)
        {
            if (count < 0 || count > bytes.Length - pos)
                throw new InvalidDataException("Invalid Lua bytecode length.");
            pos += (int)count;
        }
        private void SkipString()
        {
            ulong count = Unsigned(sizeT);
            if (count > 16 * 1024 * 1024)
                throw new InvalidDataException("Lua string too large.");
            Skip((long)count);
        }
        private object? Number()
        {
            var raw = bytes.AsSpan(pos, numberSize).ToArray();
            Skip(numberSize);
            if (little != BitConverter.IsLittleEndian)
                Array.Reverse(raw);
            return numberSize == 8 ? BitConverter.ToDouble(raw) : (double)BitConverter.ToSingle(raw);
        }

        public IReadOnlyList<Row> Parse()
        {
            SkipString();
            Skip(12); // line defined, final line, upvalues, parameters and flags
            int nCode = Count();
            var instructions = new uint[nCode];
            for (int i = 0; i < nCode; i++)
                instructions[i] = (uint)Unsigned(4);
            int nConstants = Count();
            var constants = new Constant[nConstants];
            for (int i = 0; i < constants.Length; i++)
            {
                byte kind = (byte)Unsigned(1);
                switch (kind)
                {
                    case 0:
                        constants[i] = new Constant(null, null, null);
                        break;
                    case 1:
                        constants[i] = new Constant(Unsigned(1) != 0, null, null);
                        break;
                    case 3:
                        constants[i] = new Constant(Number(), null, null);
                        break;
                    case 4:
                        int offset = pos - 1;
                        ulong count = Unsigned(sizeT);
                        if (count == 0 || count > (ulong)(bytes.Length - pos))
                            throw new InvalidDataException("Malformed Lua string constant.");
                        Skip((long)count);
                        if (!strings.TryGetValue(offset, out var text))
                            throw new InvalidDataException("Lua string-offset mismatch.");
                        if (decoded.TryGetValue(offset, out var value))
                        {
                            object boxed = value.Type == 1
                                ? BitConverter.ToDouble(value.Plaintext, 1)
                                : value.Type == 3 ? value.Plaintext[1] != 0 : value.Display;
                            constants[i] = new Constant(boxed, offset, value.Record);
                        }
                        else if (text.Value.AsSpan().SequenceEqual("_G"u8))
                            constants[i] = new Constant("_G", offset, null);
                        else
                            constants[i] = new Constant(null, offset, null);
                        break;
                    default:
                        throw new InvalidDataException("Unsupported Lua constant tag " + kind);
                }
            }

            if (Count() != 0)
                throw new NotSupportedException("Nested Lua functions require control-flow analysis.");
            // Debug info isn't used for interpreting literal table operations.
            Skip((long)Count() * 4);
            int locals = Count();
            for (int i = 0; i < locals; i++)
            {
                SkipString();
                Skip(8);
            }
            int upvalues = Count();
            for (int i = 0; i < upvalues; i++)
                SkipString();

            var registers = new object?[256];
            var tables = new List<Table>();
            // GETGLOBAL _G refers to the environment, not a NEWTABLE instruction.
            // Some generated Gateway bytecode later registers whole tables in _G.
            // Model that global container separately so SETTABLE does not throw.
            var globals = new Table { CreatedAt = -1 };
            object? Rk(int rk)
                => rk >= 256 ? (rk - 256 < constants.Length ? constants[rk - 256] : null)
                             : registers[rk];
            Constant? Field(object? value) => value is Constant c ? c : null;

            for (int pc = 0; pc < instructions.Length; pc++)
            {
                uint w = instructions[pc];
                int op = (int)(w & 63), a = (int)(w >> 6 & 255),
                    b = (int)(w >> 23 & 511), c = (int)(w >> 14 & 511),
                    bx = (int)(w >> 14);
                switch (op)
                {
                    case 0: // MOVE
                        registers[a] = registers[b];
                        break;
                    case 1: // LOADK
                        if (bx >= constants.Length)
                            throw new InvalidDataException("Bad LOADK index.");
                        registers[a] = constants[bx];
                        break;
                    case 2: // LOADBOOL
                        if (c != 0)
                            throw new NotSupportedException("Conditional LOADBOOL.");
                        registers[a] = new Constant(b != 0, null, null);
                        break;
                    case 3: // LOADNIL
                        for (int reg = a; reg <= b; reg++)
                            registers[reg] = null;
                        break;
                    case 5: // GETGLOBAL
                        // _G is the global environment. It can receive an
                        // entire registry table, not just scalar properties.
                        if (bx >= constants.Length || constants[bx].Value is not string global ||
                            global != "_G")
                            throw new NotSupportedException($"Unsupported global at instruction {pc}.");
                        registers[a] = globals;
                        break;
                    case 9: // SETTABLE
                        if (registers[a] is not Table target)
                            throw new NotSupportedException($"SETTABLE at instruction {pc} refers to an unresolved table.");
                        // Character properties contain typed scalar values.
                        // Registry registration in _G may instead store a Table;
                        // that assignment is valid and does not require a field.
                        if (ReferenceEquals(target, globals))
                            break;
                        var key = Field(Rk(b));
                        var val = Field(Rk(c));
                        if (key?.Value is string field && val != null)
                            target.Fields[field] = val;
                        break;
                    case 10: // NEWTABLE
                        var table = new Table { CreatedAt = pc };
                        registers[a] = table;
                        tables.Add(table);
                        break;
                    case 34: // SETLIST
                        // Array elements point to already-created tables. Their
                        // individual fields have already been captured via SETTABLE.
                        if (c == 0)
                        {
                            if (++pc == instructions.Length)
                                throw new InvalidDataException("Truncated SETLIST.");
                        }
                        break;
                    case 30: // RETURN
                        break;
                    default:
                        throw new NotSupportedException($"Unsupported Lua opcode {op} at instruction {pc}. No speculative registry mapping.");
                }
            }

            var result = new List<Row>();
            foreach (var table in tables)
            {
                if (!table.Fields.TryGetValue("name", out var name) ||
                    name.Value is not string internalName || internalName.Length == 0)
                    continue;

                string? Get(string field)
                {
                    if (!table.Fields.TryGetValue(field, out var value) || value.Value == null)
                        return null;
                    return value.Value is double d ? d.ToString("G17", CultureInfo.InvariantCulture)
                        : Convert.ToString(value.Value, CultureInfo.InvariantCulture);
                }
                var fields = table.Fields.Where(x => x.Value.Value != null)
                    .ToDictionary(x => x.Key, x =>
                        x.Value.Value is double d ? d.ToString("G17", CultureInfo.InvariantCulture)
                            : Convert.ToString(x.Value.Value, CultureInfo.InvariantCulture) ?? "",
                        StringComparer.Ordinal);
                int iv = name.Iv ?? -1;
                result.Add(new Row(table.CreatedAt, iv, Get("id"), internalName,
                    Get("displayName"), Get("type"), fields,
                    table.Fields.TryGetValue("displayName", out var display) ? display.Offset : null));
            }
            return result;
        }
    }

    public static IReadOnlyList<Row> Extract(byte[] compiledLua,
        IReadOnlyDictionary<int, GatewayDi2Codec.Value> decoded)
        => new Reader(compiledLua, decoded).Parse();
}
