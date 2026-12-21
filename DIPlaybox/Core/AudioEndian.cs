using static DIPlaybox.Core.AudioAsset;
namespace DIPlaybox.Core;

internal static class AudioEndian
{
    // Only convert verified layouts. Never reverse compressed Vorbis packets.
    public static byte[] ConvertOrder(AudioAsset source, bool big)
    {
        if (source.Big == big)
            return source.Data;
        var b = (byte[])source.Data.Clone();
        int Flip(int p, int width = 4)
        {
            int value = Num(b, p, source.Big, width);
            Array.Reverse(b, p, width);
            return value;
        }
        if (source.Kind == "DBNK")
        {
            b[5] = (byte)(big ? 1 : 2);
            for (int j = 16; j < 24; j += 2)
                Array.Reverse(b, j, 2);
            Array.Reverse(b, 24, 4);
            int end = 32 + 4 * Num(source.Data, 20, source.Big, 2) + source.Clips.Count * 12;
            for (int j = 32; j < end; j += 4)
                Array.Reverse(b, j, 4);
            int last = end;
            foreach (var clip in source.Clips.OrderBy(c => c.Start))
            {
                Check(clip.Start >= last, "Overlapping bank media.");
                var stream = source.Select(clip);
                Check(stream.Big == source.Big && stream.Kind is "RIFF" or "RIFX");
                ConvertOrder(stream, big).CopyTo(b, clip.Start);
                last = clip.Start + clip.Size;
            }
            return b;
        }
        Check(source.Codec == 65535 && source.Fmt == 66 && Tag(b, 12) == "fmt ",
            "Only the 66-byte Wwise Vorbis layout supports direct byte-order conversion.");
        b[3] = (byte)(big ? 'X' : 'F');
        Flip(4);
        int seek = -1;
        for (int p = 12; p < b.Length;)
        {
            string tag = Tag(b, p);
            int size = Flip(p + 4);
            p += 8;
            int end = p + size;
            switch (tag)
            {
                case "fmt ":
                    Check(p == 20 && size == 66);
                    foreach (int i in new[] { 20, 22, 32, 34, 36, 38, 56, 58, 68, 70 })
                        Array.Reverse(b, i, 2);
                    foreach (int i in new[] { 24, 28, 40, 44, 48, 52, 64, 72, 76, 80 })
                        Array.Reverse(b, i, 4);
                    seek = Flip(60);
                    break;
                case "cue ":
                    Check(size >= 4 && size == 4 + 24L * Flip(p));
                    for (int j = p + 4; j < end; j += 24)
                        foreach (int k in new[] { 0, 4, 12, 16, 20 })
                            Array.Reverse(b, j + k, 4);
                    break;
                case "LIST":
                    Check(size >= 4 && Tag(b, p) == "adtl");
                    for (int j = p + 4; j < end;)
                    {
                        Check(end - j >= 12 && Tag(b, j) == "labl");
                        int n = Flip(j + 4);
                        Check(n >= 4 && n <= end - j - 8);
                        Array.Reverse(b, j + 8, 4);
                        j += 8 + n + (n & 1);
                    }
                    break;
                case "data":
                    Check(seek >= 0 && seek % 4 == 0 && seek < size);
                    for (int j = p; j < p + seek; j += 2)
                        Array.Reverse(b, j, 2);
                    for (int j = p + seek; j < end;)
                    {
                        Check(end - j >= 2);
                        int len = Flip(j, 2);
                        Check(len <= end - j - 2);
                        j += 2 + len;
                    }
                    break;
                default:
                    throw new InvalidDataException($"Unsupported {tag} chunk. Use a PCM destination instead.");
            }
            p = end + (size & 1);
        }
        return b;
    }
}
