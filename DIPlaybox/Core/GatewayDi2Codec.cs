using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace DIPlaybox.Core;

/// <summary>
/// DI2 Gateway bytecode string codec. The uploaded gateway.lua confirms the
/// 16-byte AES key 00..0F and record-specific IV:
/// ASCII("0123456789012345") XOR (little-endian 32-bit record number repeated 4x).
/// The record counter is inferred from each string and is not guessed on save.
/// Entries that fail strict unambiguous decoding stay opaque/read-only.
/// </summary>
public static class GatewayDi2Codec
{
    private static readonly byte[] Key = Enumerable.Range(0, 16).Select(x => (byte)x).ToArray();
    private static readonly byte[] BaseIv = Encoding.ASCII.GetBytes("0123456789012345");

    public sealed record Value(int Record, byte Type, byte[] Plaintext)
    {
        public string Display => Type switch
        {
            2 => Encoding.Latin1.GetString(Plaintext, 1, Plaintext.Length - 1),
            1 => BitConverter.ToDouble(Plaintext, 1).ToString("G17", CultureInfo.InvariantCulture),
            3 => Plaintext[1] == 1 ? "true" : "false",
            _ => "<unknown>"
        };
    }

    private static byte[] IvFor(int counter)
    {
        var iv = BaseIv.ToArray();
        for (int i = 0; i < iv.Length; i++)
            iv[i] ^= (byte)((counter >> (8 * (i % 4))) & 255);
        return iv;
    }

    private static bool ValidTagged(byte[] bytes)
    {
        if (bytes.Length == 0)
            return false;
        return bytes[0] switch
        {
            2 => bytes.Length >= 2 && bytes.AsSpan(1).IndexOf((byte)0) < 0 &&
                 bytes.AsSpan(1).ToArray().All(c => c >= 32 && c <= 126),
            1 => bytes.Length == 9 && Numeric(bytes),
            3 => bytes.Length == 2 && bytes[1] <= 1,
            _ => false
        };
    }

    private static bool Numeric(byte[] bytes)
    {
        double value = BitConverter.ToDouble(bytes, 1);
        // Gateway values in the verified sample are finite non-negative integers.
        return double.IsFinite(value) && value >= 0 && value <= 1e11 &&
               value == Math.Truncate(value);
    }

    private static byte[]? RemovePadding(byte[] data)
    {
        byte pad = data[^1];
        if (pad < 1 || pad > 16)
            return null;
        for (int i = data.Length - pad; i < data.Length; i++)
            if (data[i] != pad)
                return null;
        return data[..^pad];
    }

    /// <summary>
    /// Match the record-derived IV against known Gateway typed values.
    /// Failure/ambiguity is explicit; a false match must never be used for editing.
    /// </summary>
    public static bool TryDecode(byte[] ciphertext, out Value? value)
    {
        value = null;
        if (ciphertext.Length is < 16 or > 65536 || ciphertext.Length % 16 != 0)
            return false;

        using var aes = Aes.Create();
        aes.Key = Key;
        aes.IV = BaseIv;
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.None;
        byte[] basePlain;
        using (var dec = aes.CreateDecryptor())
            basePlain = dec.TransformFinalBlock(ciphertext, 0, ciphertext.Length);

        // Only the first CBC plaintext block depends on the IV.
        // For the supplied DI2 sample, counters range between 0 and 90 in
        // each data section. Search conservatively, not arbitrary key guesses.
        for (int record = 0; record <= 255; record++)
        {
            byte[] trial = basePlain.ToArray();
            byte[] mask = IvFor(record);
            for (int i = 0; i < 16; i++)
                trial[i] ^= (byte)(mask[i] ^ BaseIv[i]);
            byte[]? plain = RemovePadding(trial);
            if (plain == null || !ValidTagged(plain))
                continue;
            if (value != null)
            {
                value = null;
                return false;
            }
            value = new Value(record, plain[0], plain);
        }
        return value != null;
    }

    public static byte[] Encrypt(Value original, string newText)
    {
        if (original.Type != 2)
            throw new NotSupportedException("This editor only modifies decoded Gateway string values.");
        if (newText.Length == 0 || newText.Any(c => c < 32 || c > 126))
            throw new ArgumentException("Use nonempty printable ASCII for Gateway string edits.", nameof(newText));
        byte[] body = Encoding.ASCII.GetBytes(newText);
        return EncryptBytes(original.Record, new byte[] { 2 }.Concat(body).ToArray());
    }

    public static byte[] EncryptBytes(int counter, byte[] taggedPlain)
    {
        if (counter is < 0 or > 255 || !ValidTagged(taggedPlain))
            throw new InvalidDataException("Invalid Gateway counter or typed payload.");
        using var aes = Aes.Create();
        aes.Key = Key;
        aes.IV = IvFor(counter);
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.PKCS7;
        using var enc = aes.CreateEncryptor();
        return enc.TransformFinalBlock(taggedPlain, 0, taggedPlain.Length);
    }

    public static bool Verify(byte[] ciphertext, Value decoded) =>
        EncryptBytes(decoded.Record, decoded.Plaintext).AsSpan().SequenceEqual(ciphertext);
}
