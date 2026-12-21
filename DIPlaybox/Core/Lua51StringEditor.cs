using System.Buffers.Binary;
using System.Text;

namespace DIPlaybox.Core;

/// <summary>
/// In-process Lua 5.1 compiled-chunk string editor. No Java, luac, or
/// external executable is involved. Only Lua string constants are rewritten;
/// instruction words and other bytes are preserved verbatim.
/// </summary>
public static class Lua51StringEditor
{
    public sealed record Entry(int ConstantOffset, int PayloadOffset, int ByteCount, int SizeFieldOffset,
        int SizeFieldWidth, string Prototype, int Index, byte[] Value)
    {
        public string Preview => Encoding.Latin1.GetString(Value);
    }

    private sealed class Parser
    {
        private readonly byte[] data;
        private readonly bool little;
        private readonly int sizeT, integerSize, numberSize;
        private int position, prototypes;
        internal readonly List<Entry> Entries = new();

        internal Parser(byte[] bytes)
        {
            data = bytes;
            if (bytes.Length < 12 || bytes[0] != 0x1B || bytes[1] != 0x4C ||
                bytes[2] != 0x75 || bytes[3] != 0x61 || bytes[4] != 0x51 || bytes[5] != 0)
                throw new InvalidDataException("Expected standard Lua 5.1 compiled bytecode.");
            if (bytes[6] > 1 || bytes[7] != 4 || bytes[9] != 4 ||
                bytes[8] is not (4 or 8) || bytes[10] is not (4 or 8) ||
                bytes[11] != 0)
                throw new NotSupportedException("Unsupported Lua 5.1 header layout.");
            little = bytes[6] == 1;
            integerSize = bytes[7];
            sizeT = bytes[8];
            numberSize = bytes[10];
            position = 12;
        }

        private void Skip(long amount)
        {
            if (amount < 0 || amount > data.Length - position)
                throw new InvalidDataException("Truncated or malformed Lua bytecode.");
            position += (int)amount;
        }

        private ulong Unsigned(int width)
        {
            Skip(width);
            ReadOnlySpan<byte> input = data.AsSpan(position - width, width);
            ulong value = 0;
            for (int i = 0; i < width; i++)
                value = (value << 8) | input[little ? width - i - 1 : i];
            return value;
        }

        private int Count()
        {
            ulong value = Unsigned(integerSize);
            if (value > 1_000_000)
                throw new InvalidDataException("Unreasonably large Lua record count.");
            return checked((int)value);
        }

        private (int Offset, int PayloadOffset, int Length, byte[]? Value) ReadString()
        {
            int sizeFieldOffset = position;
            ulong n = Unsigned(sizeT);
            int payloadOffset = position;
            if (n == 0)
                return (sizeFieldOffset, payloadOffset, 0, null);
            if (n > 16 * 1024 * 1024 || n > (ulong)(data.Length - position))
                throw new InvalidDataException("Invalid Lua string length.");
            int size = (int)n;
            if (data[position + size - 1] != 0)
                throw new InvalidDataException("Lua string must end in a zero byte.");
            byte[] value = data.AsSpan(position, size - 1).ToArray();
            Skip(size);
            return (sizeFieldOffset, payloadOffset, value.Length, value);
        }

        private void Prototype(string path, int depth)
        {
            if (depth > 48 || ++prototypes > 10_000)
                throw new InvalidDataException("Lua prototype nesting limit exceeded.");
            ReadString(); // function source name
            Skip(integerSize * 2 + 4); // line definitions + upvalue/parameter flags
            Skip((long)Count() * 4); // instructions
            int constants = Count();
            for (int i = 0; i < constants; i++)
            {
                int constantOffset = position;
                Skip(1);
                byte tag = data[constantOffset];
                switch (tag)
                {
                    case 0:
                        break;
                    case 1:
                        Skip(1);
                        break;
                    case 3:
                        Skip(numberSize);
                        break;
                    case 4:
                        var item = ReadString();
                        if (item.Value == null)
                            throw new InvalidDataException("Null string constant.");
                        Entries.Add(new Entry(constantOffset, item.PayloadOffset, item.Length,
                            item.Offset, sizeT, path, i, item.Value));
                        break;
                    default:
                        throw new InvalidDataException($"Unknown Lua constant tag: {tag}.");
                }
            }

            int children = Count();
            for (int i = 0; i < children; i++)
                Prototype(path + "/" + i, depth + 1);
            Skip((long)Count() * integerSize); // source lines
            int locals = Count();
            for (int i = 0; i < locals; i++)
            {
                ReadString();
                Skip(integerSize * 2);
            }
            int upvalues = Count();
            for (int i = 0; i < upvalues; i++)
                ReadString();
        }

        internal List<Entry> Run()
        {
            Prototype("root", 0);
            // Some DI chunks append a four-byte zero terminator after the final prototype.
            // Preserve it verbatim rather than normalizing or discarding it.
            if (position != data.Length && !(data.Length - position == 4 &&
                data.AsSpan(position, 4).SequenceEqual(new byte[4])))
                throw new InvalidDataException("Unexpected trailing bytes in Lua bytecode.");
            return Entries;
        }
    }

    public static IReadOnlyList<Entry> Inspect(byte[] bytecode)
    {
        if (bytecode.Length > 16 * 1024 * 1024)
            throw new InvalidDataException("Lua source exceeds 16 MiB safety limit.");
        return new Parser(bytecode).Run();
    }

    /// <summary>
    /// Apply edits by constant offset. The replacement bytes are raw Lua string data,
    /// not quoted source code. Rejects stale offsets and verifies untouched constants.
    /// </summary>
    public static byte[] Replace(byte[] original, IReadOnlyDictionary<int, byte[]> replacements)
    {
        var entries = Inspect(original);
        var byOffset = entries.ToDictionary(e => e.ConstantOffset);
        if (replacements.Count > entries.Count)
            throw new InvalidDataException("Too many requested edits.");
        foreach (var replacement in replacements)
        {
            if (!byOffset.ContainsKey(replacement.Key))
                throw new InvalidDataException($"Unknown constant offset: 0x{replacement.Key:X}.");
            if (replacement.Value.Length > 16 * 1024 * 1024 - 1)
                throw new InvalidDataException("Replacement is too large.");
        }

        byte[] result = original.ToArray();
        foreach (var pair in replacements.OrderByDescending(pair => pair.Key))
        {
            Entry old = byOffset[pair.Key];
            byte[] payload = pair.Value;
            byte[] patched = new byte[old.SizeFieldWidth + payload.Length + 1];
            ulong length = checked((ulong)payload.Length + 1);
            for (int i = 0; i < old.SizeFieldWidth; i++)
                patched[old.SizeFieldWidth - 1 - i] = (byte)(length >> (8 * i));
            bool littleEndian = original[6] == 1;
            if (littleEndian)
                Array.Reverse(patched, 0, old.SizeFieldWidth);
            payload.CopyTo(patched.AsSpan(old.SizeFieldWidth));
            int sectionStart = old.SizeFieldOffset;
            int oldSectionLength = old.SizeFieldWidth + old.ByteCount + 1;
            var output = new byte[result.Length - oldSectionLength + patched.Length];
            Buffer.BlockCopy(result, 0, output, 0, sectionStart);
            Buffer.BlockCopy(patched, 0, output, sectionStart, patched.Length);
            Buffer.BlockCopy(result, sectionStart + oldSectionLength,
                output, sectionStart + patched.Length,
                result.Length - sectionStart - oldSectionLength);
            result = output;
        }

        var modified = Inspect(result);
        if (modified.Count != entries.Count)
            throw new InvalidDataException("Post-edit Lua parsing returned a different constant count.");
        for (int i = 0; i < entries.Count; i++)
        {
            byte[] expected = replacements.TryGetValue(entries[i].ConstantOffset, out var changed)
                ? changed : entries[i].Value;
            if (!expected.AsSpan().SequenceEqual(modified[i].Value))
                throw new InvalidDataException($"Post-edit Lua constant #{i} did not match.");
        }
        return result;
    }
}
