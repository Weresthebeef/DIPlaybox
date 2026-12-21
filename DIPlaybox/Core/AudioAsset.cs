using System.Text;
using System.Buffers.Binary;

namespace DIPlaybox.Core;

internal sealed class AudioAsset
{
    public const int Limit = 256 * 1024 * 1024;
    public record Clip(string Name, int Start, int Size, int Subsong = 0)
    {
        public override string ToString() => Name;
    }
    public readonly List<Clip> Clips = new();
    public readonly byte[] Data;
    public readonly bool Wrapped;
    public readonly string Kind, Info;
    public bool Big => Kind == "RIFX" || Kind == "DBNK" && Data[5] == 1;
    public int Codec
    {
        get;
    }
    public int Channels
    {
        get;
    }
    public int Rate
    {
        get;
    }
    public int Fmt
    {
        get;
    }
    public int Start
    {
        get;
    }
    public int Size
    {
        get;
    }
    public int Bits
    {
        get;
    }
    public string Extension => Kind switch
    {
        "FSB5" => ".fsb",
        "DBNK" => ".dbnk",
        "BKHD" => ".bnk",
        "OggS" => ".ogg",
        "fLaC" => ".flac",
        _ => Codec == 1 && Fmt == 16 && !Big ? ".wav" : ".wem"
    };
    public static void Check(bool ok, string message = "Malformed or incomplete audio file.")
    {
        if (!ok)
            throw new InvalidDataException(message);
    }
    internal static string Tag(byte[] b, int p) => Encoding.ASCII.GetString(b, p, 4);
    public static int Num(byte[] b, int p, bool big, int width = 4)
    {
        Check(p >= 0 && p <= b.Length - width);
        var s = b.AsSpan(p, width);
        if (width == 2)
            return big ? BinaryPrimitives.ReadUInt16BigEndian(s) : BinaryPrimitives.ReadUInt16LittleEndian(s);
        int n = big ? BinaryPrimitives.ReadInt32BigEndian(s) : BinaryPrimitives.ReadInt32LittleEndian(s);
        Check(n >= 0);
        return n;
    }
    static bool Known(string s) => s is "RIFF" or "RIFX" or "DBNK" or "FSB5" or "BKHD" or "OggS" or "fLaC";
    public static AudioAsset Open(string path)
    {
        using var f = File.OpenRead(path);
        Check(f.Length is >= 12 and <= Limit, "Choose a standalone audio file up to 256 MiB.");
        var data = new byte[f.Length];
        f.ReadExactly(data);
        return new(data);
    }
    public AudioAsset(byte[] input)
    {
        Check(input.Length is >= 12 and <= Limit);
        Wrapped = !Known(Tag(input, 0));
        Check(!Wrapped || Known(Tag(ArchiveService.Ctr(input[..12]), 0)),
            "Unrecognized audio header. Select a WEM, WAV, FSB5, DBNK, Wwise BNK, FLAC or Ogg file.");
        Data = Wrapped ? ArchiveService.Ctr(input) : input;
        var b = Data;
        Kind = Tag(b, 0);
        int N(int p, int width = 4) => Num(b, p, Big, width);
        string order = Big ? "big-endian" : "little-endian";
        if (Kind is "RIFF" or "RIFX")
        {
            Check(Tag(b, 8) == "WAVE" && (N(4) == b.Length - 8 || (!Big && N(4) == b.Length && b.Length >= 56 && Tag(b, 12) == "fmt " && N(16) == 36 && N(20, 2) == 65532)), "Incomplete RIFF/RIFX WAVE or bank prefetch fragment.");
            for (int p = 12; p < b.Length;)
            {
                int n = N(p + 4);
                Check(n <= b.Length - p - 8);
                string tag = Tag(b, p);
                p += 8;
                if (tag == "fmt ")
                {
                    Check(n >= 16 && Fmt == 0);
                    Fmt = n;
                    Codec = N(p, 2);
                    Channels = N(p + 2, 2);
                    Rate = N(p + 4);
                    Bits = N(p + 14, 2);
                }
                if (tag == "data")
                {
                    Check(Size == 0);
                    Start = p;
                    Size = n;
                }
                p += n + (n & 1);
            }
            Check(Size > 0 && Rate > 0 && Channels is > 0 and <= 32);
            string codec = Codec switch
            {
                65535 => "Wwise Vorbis",
                65532 => "ATRAC9",
                1 => "PCM " + Bits + "-bit",
                2 => "ADPCM",
                3 => "IEEE float",
                65534 => "Extensible PCM",
                _ => $"codec 0x{Codec:X4}"
            };
            Info = $"{Kind} WAVE • {codec} • {order} • {Channels} ch • {Rate:N0} Hz";
        }
        else if (Kind == "FSB5")
        {
            int count = N(8), head = N(4) == 1 ? 60 : 52, table = head + N(12);
            Check(count is > 0 and <= 65535 && table >= head && (long)table + N(16) + N(20) == b.Length && N(12) >= 8 * count);
            for (int i = 0; i < count; i++)
            {
                string name = "";
                if (N(16) >= 4 * count)
                {
                    int off = N(table + 4 * i);
                    Check(off < N(16));
                    name = Label(table + off, N(16) - off);
                }
                Clips.Add(new($"{i + 1}  {name}", 0, b.Length, i + 1));
            }
            string mode = N(24) switch
            {
                2 => "PCM16",
                11 => "Vorbis",
                10 => "MPEG",
                7 => "IMA ADPCM",
                _ => $"mode {N(24)}"
            };
            Info = $"FMOD FSB5 • {mode} • {count} streams";
        }
        else if (Kind == "DBNK")
        {
            Check(b.Length >= 32 && b[4] == 8 && b[5] is 1 or 2, "Unknown dialogue bank version.");
            int table = 32 + N(20, 2) * 4, count = N(22, 2);
            Check(count > 0 && table + 12 * count <= b.Length);
            for (int i = 0; i < count; i++)
            {
                int j = table + i * 12, p = N(j + 4), n = N(j + 8);
                Check(p >= table + count * 12 && n >= 12 && p <= b.Length - n);
                Clips.Add(new($"{i + 1}  {Label(N(j), 80)}", p, n));
            }
            Info = $"DI dialogue bank v8 • {order} • {count} clips";
        }
        else if (Kind == "BKHD")
        {
            bool be = Num(b, 4, false) > b.Length - 8;
            int index = 0, count = 0, media = 0, size = 0;
            for (int p = 0; p < b.Length;)
            {
                int n = Num(b, p + 4, be);
                Check(n <= b.Length - p - 8);
                if (Tag(b, p) == "DIDX")
                {
                    Check(n % 12 == 0 && n / 12 <= 65535);
                    index = p + 8;
                    count = n / 12;
                }
                if (Tag(b, p) == "DATA")
                {
                    media = p + 8;
                    size = n;
                }
                p += 8 + n;
            }
            for (int i = 0; i < count; i++)
            {
                int j = index + 12 * i, off = Num(b, j + 4, be), n = Num(b, j + 8, be);
                Check(media > 0 && n <= size && off <= size - n);
                uint id = be ? BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(j)) : BitConverter.ToUInt32(b, j);
                Clips.Add(new($"{i + 1}  Media {id}", media + off, n));
            }
            Info = $"Wwise BNK • version {Num(b, 8, be)} • {count} embedded media entries";
            if (count == 0)
                Info += " • external streams only";
        }
        else
            Info = Kind == "OggS" ? "Ogg audio" : "FLAC audio";
        if (Clips.Count == 0 && Kind != "BKHD")
            Clips.Add(new("1  Entire stream", 0, b.Length));
    }
    string Label(int pos, int limit)
    {
        Check(pos < Data.Length);
        int end = Array.IndexOf(Data, (byte)0, pos, Math.Min(Data.Length - pos, Math.Min(limit, 256)));
        return end < 0 ? "" : Encoding.UTF8.GetString(Data, pos, end - pos);
    }
    public AudioAsset Select(Clip clip) => Kind is "DBNK" or "BKHD"
        ? new(Data.AsSpan(clip.Start, clip.Size).ToArray()) : this;
}
