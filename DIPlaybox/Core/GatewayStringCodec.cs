using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace DIPlaybox.Core;

/// <summary>
/// Experimental DI3 Gateway string codec, ported from the research tool
/// di3_gateway.py. Compatibility with DI2 has NOT been established.
/// Never apply this to a game file without a verified round trip.
/// </summary>
public static class GatewayStringCodec
{
    private static readonly byte[] Key = Convert.FromHexString("000102030405060708090A0B0C0D0E0F");
    private static readonly byte[] Iv = Encoding.ASCII.GetBytes("0123456789012345");

    public static byte[] EncryptString(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var latin1 = Encoding.Latin1.GetBytes(value);
        if (Encoding.Latin1.GetString(latin1) != value)
            throw new ArgumentException("This experimental codec only supports Latin-1 characters.", nameof(value));
        return Encrypt(new byte[] { 2 }.Concat(latin1).ToArray());
    }

    public static byte[] Encrypt(byte[] taggedPlaintext)
    {
        using var aes = Aes.Create();
        aes.Key = Key;
        aes.IV = Iv;
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.PKCS7;
        using var transform = aes.CreateEncryptor();
        return transform.TransformFinalBlock(taggedPlaintext, 0, taggedPlaintext.Length);
    }

    public static byte[] Decrypt(byte[] ciphertext)
    {
        if (ciphertext.Length == 0 || ciphertext.Length % 16 != 0)
            throw new InvalidDataException("Encrypted Gateway value must be a multiple of 16 bytes.");
        using var aes = Aes.Create();
        aes.Key = Key;
        aes.IV = Iv;
        aes.Mode = CipherMode.CBC;
        // The research Python codec accepts incorrect padding. We deliberately
        // reject it so that wrong profiles cannot silently return garbage.
        aes.Padding = PaddingMode.PKCS7;
        using var transform = aes.CreateDecryptor();
        return transform.TransformFinalBlock(ciphertext, 0, ciphertext.Length);
    }

    public static string Describe(byte[] taggedPlaintext)
    {
        if (taggedPlaintext.Length == 0)
            throw new InvalidDataException("Empty Gateway plaintext.");
        return taggedPlaintext[0] switch
        {
            2 => Encoding.Latin1.GetString(taggedPlaintext, 1, taggedPlaintext.Length - 1),
            1 when taggedPlaintext.Length == 9 => BitConverter.ToDouble(taggedPlaintext, 1)
                .ToString("G17", CultureInfo.InvariantCulture),
            3 => "Boolean (raw): " + Convert.ToHexString(taggedPlaintext.AsSpan(1)),
            _ => throw new InvalidDataException("Unexpected Gateway type tag or length.")
        };
    }

    /// <summary>Write a quoted Lua 5.1 literal with lossless 3-digit decimal escapes.</summary>
    public static string ToLuaLiteral(byte[] bytes)
    {
        var sb = new StringBuilder("\"");
        foreach (byte value in bytes)
        {
            if (value == (byte)'"')
                sb.Append("\\\"");
            else if (value == (byte)'\\')
                sb.Append("\\\\");
            else if (value >= 32 && value <= 126)
                sb.Append((char)value);
            else
                sb.Append('\\').Append(value.ToString("D3", CultureInfo.InvariantCulture));
        }
        return sb.Append('"').ToString();
    }

    /// <summary>
    /// Parse the contents of a quoted Lua literal, or an unquoted hex string.
    /// Only supported Lua 5.1 short-string escapes are accepted.
    /// </summary>
    public static byte[] ParseCiphertext(string input)
    {
        input = input.Trim();
        if (input.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            return Convert.FromHexString(input[2..]);
        if (input.Length >= 2 && input[0] == '"' && input[^1] == '"')
            input = input[1..^1];
        else
            return Convert.FromHexString(input.Replace(" ", "").Replace("-", ""));
        var output = new List<byte>(input.Length);
        for (int i = 0; i < input.Length; i++)
        {
            char c = input[i];
            if (c != '\\')
            {
                if (c > 255)
                    throw new FormatException("Non-Latin-1 byte in Lua literal.");
                output.Add((byte)c);
                continue;
            }
            if (++i == input.Length)
                throw new FormatException("Incomplete Lua escape.");
            c = input[i];
            if (c >= '0' && c <= '9')
            {
                int n = c - '0', count = 1;
                while (count < 3 && i + 1 < input.Length && input[i + 1] >= '0' && input[i + 1] <= '9')
                {
                    n = n * 10 + (input[++i] - '0');
                    count++;
                }
                if (n > 255)
                    throw new FormatException("Lua decimal escape above 255.");
                output.Add((byte)n);
                continue;
            }
            output.Add(c switch
            {
                'a' => (byte)7,
                'b' => (byte)8,
                'f' => (byte)12,
                'n' => (byte)10,
                'r' => (byte)13,
                't' => (byte)9,
                'v' => (byte)11,
                '\\' => (byte)92,
                '"' => (byte)34,
                '\'' => (byte)39,
                _ => throw new FormatException("Unsupported Lua escape: \\" + c)
            });
        }
        return output.ToArray();
    }

    public static bool VerifyRoundTrip(byte[] ciphertext)
    {
        byte[] clear = Decrypt(ciphertext);
        return Encrypt(clear).AsSpan().SequenceEqual(ciphertext);
    }
}
