using System.Buffers.Binary;
using System.Security.Cryptography;

namespace DIPlaybox.Core;

public enum ArchiveEncryptionProfile
{
    Unknown, StandardZip, StandardDi, PcAlternate, ConsoleAlternate, PlainIndexed
}

/// <summary>Signature-based archive profiles and the shared AES-CTR stream transform.</summary>
public static class ArchiveEncryption
{
    private static readonly byte[] StandardKey = Convert.FromHexString("681BBEEA63160188F9B7945104A51499");
    private static readonly byte[] PcAlternateKey = Convert.FromHexString("7DDD6D92F3A46ABAF061EBC3C01D7D88");
    private static readonly byte[] ConsoleAlternateKey = Convert.FromHexString("3E9FB2A6BE59CCCBD904BEEFFFE118FB");

    public static ArchiveEncryptionProfile Detect(ReadOnlySpan<byte> header)
    {
        if (header.Length < 4)
            return ArchiveEncryptionProfile.Unknown;
        if (header[0] == 0x50 && header[1] == 0x4B &&
            ((header[2] == 3 && header[3] == 4) || (header[2] == 5 && header[3] == 6) || (header[2] == 7 && header[3] == 8)))
            return ArchiveEncryptionProfile.StandardZip;
        return BinaryPrimitives.ReadUInt32BigEndian(header) switch
        {
            0x149763EA => ArchiveEncryptionProfile.StandardDi,
            0xBD8374C0 => ArchiveEncryptionProfile.PcAlternate,
            0x1181FD42 => ArchiveEncryptionProfile.ConsoleAlternate,
            0x504BFFFF => ArchiveEncryptionProfile.PlainIndexed,
            _ => ArchiveEncryptionProfile.Unknown
        };
    }

    public static byte[] Transform(ReadOnlySpan<byte> input, ArchiveEncryptionProfile profile, long position = 0)
    {
        byte[] output = input.ToArray();
        TransformInPlace(output, profile, position);
        return output;
    }

    public static void TransformInPlace(Span<byte> buffer, ArchiveEncryptionProfile profile, long position = 0)
    {
        if (position < 0)
            throw new ArgumentOutOfRangeException(nameof(position));
        byte[] key = profile switch
        {
            ArchiveEncryptionProfile.StandardDi => StandardKey,
            ArchiveEncryptionProfile.PcAlternate => PcAlternateKey,
            ArchiveEncryptionProfile.ConsoleAlternate => ConsoleAlternateKey,
            _ => throw new NotSupportedException($"No verified AES profile for {profile}.")
        };
        using var aes = Aes.Create();
        aes.Key = key;
        aes.Mode = CipherMode.ECB;
        aes.Padding = PaddingMode.None;
        using var transform = aes.CreateEncryptor();
        byte[] counter = new byte[16], block = new byte[16];
        BinaryPrimitives.WriteUInt64BigEndian(counter.AsSpan(8), (ulong)(position / 16));
        int skip = (int)(position % 16);
        int offset = 0;
        while (offset < buffer.Length)
        {
            transform.TransformBlock(counter, 0, 16, block, 0);
            int count = Math.Min(16 - skip, buffer.Length - offset);
            for (int i = 0; i < count; i++)
                buffer[offset + i] ^= block[skip + i];
            offset += count;
            skip = 0;
            for (int i = 15; i >= 0; i--)
                if (++counter[i] != 0)
                    break;
        }
    }

    public static int EncryptedPayloadLength(string memberName, int packedLength)
    {
        if (packedLength < 0)
            throw new ArgumentOutOfRangeException(nameof(packedLength));
        return memberName.EndsWith(".dct", StringComparison.OrdinalIgnoreCase) ? packedLength : Math.Min(512, packedLength);
    }
}
