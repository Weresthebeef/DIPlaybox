namespace DIPlaybox.Core;

internal static class FsbMpeg
{
    private static readonly int[] Mpeg1Rates = [44100, 48000, 32000];
    private static readonly int[] Mpeg1Bitrates = [0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320];
    private static readonly int[] LowBitrates = [0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160];

    public static (byte[] Data, int Frames) ConvertFramePacking(
        ReadOnlySpan<byte> input, int rate, int channels, bool fromBank, int expectedFrames = int.MaxValue)
    {
        using var output = new MemoryStream();
        int frames = 0;
        while (!input.IsEmpty)
        {
            if (fromBank && input.Length < 32 && input.IndexOfAnyExcept((byte)0) < 0)
                break;
            if (input.Length < 4 || input[0] != 255 || (input[1] & 0xe6) != 0xe2)
                throw new InvalidDataException("Expected a raw MPEG Layer III frame.");
            int version = (input[1] >> 3) & 3;
            int bitrateIndex = input[2] >> 4;
            int rateIndex = (input[2] >> 2) & 3;
            if (version == 1 || bitrateIndex is 0 or 15 || rateIndex == 3)
                throw new InvalidDataException("Unsupported MPEG frame header.");
            int divisor = version == 3 ? 1 : version == 2 ? 2 : 4;
            int frameRate = Mpeg1Rates[rateIndex] / divisor;
            int frameChannels = (input[3] >> 6) == 3 ? 1 : 2;
            int bitrate = (version == 3 ? Mpeg1Bitrates : LowBitrates)[bitrateIndex];
            int length = ((version == 3 ? 144000 : 72000) * bitrate / frameRate) + ((input[2] >> 1) & 1);
            int padding = (-length) & 3;
            int consumed = length + (fromBank ? padding : 0);
            if (frameRate != rate || frameChannels != channels || length > input.Length)
                throw new InvalidDataException("MPEG frame layout differs from the bank sample.");
            output.Write(input[..length]);
            if (!fromBank)
                output.Write(new byte[padding]);
            frames = checked(frames + (version == 3 ? 1152 : 576));
            if (fromBank && frames >= expectedFrames)
                break;
            if (consumed > input.Length)
                throw new InvalidDataException("Incomplete MPEG frame padding.");
            input = input[consumed..];
        }
        if (frames == 0)
            throw new InvalidDataException("The MPEG sample contains no frames.");
        return (output.ToArray(), frames);
    }
}

