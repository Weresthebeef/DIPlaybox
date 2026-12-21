using System.Diagnostics;
using System.Buffers.Binary;
using static DIPlaybox.Core.AudioAsset;
namespace DIPlaybox.Core;

internal static class AudioConvert
{
    public record Target(string Title, string Suffix, bool Big = false, bool Bank = false, bool Direct = false)
    {
        public override string ToString() => Title;
        public bool GameFile => Suffix.EndsWith(".wem") || Bank;
    }
    public static readonly string Output = Path.Combine(AppContext.BaseDirectory, "Output", "Audio");
    public static string Decoder => Path.Combine(AppContext.BaseDirectory, "Tools", "vgmstream", "vgmstream-cli.exe");
    public static IEnumerable<Target> Options(AudioAsset bank, AudioAsset? clip)
    {
        if (clip?.Codec == 65535 && clip.Fmt == 66)
        {
            yield return new("DI 3.0 PC • WEM Vorbis (preserve packets)", "pc.wem", Direct: true);
            yield return new("DI 3.0 Wii U • WEM Vorbis (preserve packets)", "wiiu.wem", true, Direct: true);
            yield return new("DI 3.0 PS4 • WEM Vorbis (preserve packets)", "ps4.wem", Direct: true);
        }
        if (clip != null)
        {
            yield return new("WAV • PCM16", "pcm.wav");
            yield return new("DI 2.0 PC • FMOD FSB5 PCM16 (one sample)", "di2.fsb");
            yield return new("DI 3.0 PC • Wwise PCM16", "pc-pcm.wem");
            yield return new("DI 3.0 Wii U • Wwise PCM16", "wiiu-pcm.wem", true);
            yield return new("DI 3.0 PS4 • Wwise PCM16", "ps4-pcm.wem");
            if (clip.Kind is "RIFF" or "RIFX" && clip.Extension == ".wem")
                yield return new("Original WEM • unchanged media", "original.wem", clip.Big, Direct: true);
        }
        if (bank.Kind == "DBNK")
        {
            yield return new("Entire DBNK • PC / PS4 little-endian", "le.dbnk", false, true, true);
            yield return new("Entire DBNK • Wii U big-endian", "be.dbnk", true, true, true);
        }
    }
    public static AudioAsset Decode(AudioAsset a, int stream)
    {
        if (a.Codec == 1 && !a.Big && a.Bits == 16)
            return a;
        Check(File.Exists(Decoder), "Install vgmstream-cli and its DLLs under Tools\\vgmstream beside DIPlaybox.");
        var temp = Directory.CreateTempSubdirectory("PlayboxAudio-");
        try
        {
            string input = Path.Combine(temp.FullName, "source" + a.Extension);
            string wav = Path.Combine(temp.FullName, "decoded.wav");
            File.WriteAllBytes(input, a.Data);
            var psi = new ProcessStartInfo(Decoder) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = temp.FullName };
            foreach (string arg in new[] { "-i", "-W", "1", "-s", Math.Max(1, stream).ToString(), "-o", wav, input })
                psi.ArgumentList.Add(arg);
            using var proc = Process.Start(psi) ?? throw new IOException("Cannot start decoder.");
            var timer = Stopwatch.StartNew();
            while (!proc.WaitForExit(200))
            {
                if (timer.Elapsed.TotalMinutes < 3 && (!File.Exists(wav) || new FileInfo(wav).Length <= Limit))
                    continue;
                proc.Kill(true);
                proc.WaitForExit();
                throw new IOException("Decoder exceeded the time or size limit.");
            }
            Check(proc.ExitCode == 0 && File.Exists(wav), "The decoder could not read this stream. Check for missing or incomplete media.");
            var decoded = Open(wav);
            Check(decoded.Codec is 1 or 65534 && decoded.Bits == 16 && !decoded.Big, "Expected a decoded PCM16 stream.");
            return decoded;
        }
        finally { temp.Delete(true); }
    }
    public static byte[] Pcm(AudioAsset a, Target t)
    {
        int ch = a.Channels, rate = a.Rate, n = a.Size;
        Check(a.Bits == 16 && !a.Big && a.Codec is 1 or 65534 && n % (2 * ch) == 0 && rate <= 384000);
        Check(ch <= 2, "PCM export currently requires mono or stereo.");
        bool fsb = t.Suffix.EndsWith(".fsb"), wem = t.Suffix.EndsWith(".wem");
        int offset = fsb ? 100 : wem ? 52 : 44;
        int size = fsb ? (n + 31) & ~31 : n;
        Check(size <= Limit - offset, "Encoded output exceeds 256 MiB.");
        var b = new byte[offset + size];
        void Write(int p, int x, int width = 4)
        {
            for (int i = 0; i < width; i++)
                b[p + (t.Big ? width - 1 - i : i)] = (byte)(x >> (8 * i));
        }
        if (fsb)
        {
            int index = Array.IndexOf(new[] { 4000, 8000, 11000, 11025, 16000, 22050, 24000, 32000, 44100, 48000, 96000 }, rate);
            Check(index >= 0, "This FSB5 profile requires a standard sample rate.");
            "FSB5"u8.CopyTo(b);
            Write(4, 1);
            Write(8, 1);
            Write(12, 8);
            Write(16, 32);
            Write(20, size);
            Write(24, 2);
            ulong mode = ((ulong)(n / (ch * 2)) << 34) | ((ulong)(uint)(ch - 1) << 5) | ((ulong)(uint)index << 1);
            BinaryPrimitives.WriteUInt64LittleEndian(b.AsSpan(60), mode);
            Write(68, 4);
            "Playbox"u8.CopyTo(b.AsSpan(72));
        }
        else
        {
            (t.Big ? "RIFX"u8 : "RIFF"u8).CopyTo(b);
            Write(4, b.Length - 8);
            "WAVEfmt "u8.CopyTo(b.AsSpan(8));
            Write(16, wem ? 24 : 16);
            Write(20, 1, 2);
            Write(22, ch, 2);
            Write(24, rate);
            Write(28, rate * ch * 2);
            Write(32, ch * 2, 2);
            Write(34, 16, 2);
            if (wem)
            {
                Write(36, 6, 2);
                Write(40, ch == 1 ? 4 : 3);
            }
            "data"u8.CopyTo(b.AsSpan(offset - 8));
            Write(offset - 4, n);
        }
        a.Data.AsSpan(a.Start, n).CopyTo(b.AsSpan(offset));
        if (t.Big)
        for (int i = offset; i < b.Length; i += 2)
            (b[i], b[i + 1]) = (b[i + 1], b[i]);
        return b;
    }
    public static string Save(string path, AudioAsset bank, Clip clip, Target target, bool wrap)
    {
        var a = target.Bank ? bank : bank.Select(clip);
        byte[] raw;
        if (target.Direct)
        {
            raw = AudioEndian.ConvertOrder(a, target.Big);
            var check = new AudioAsset(raw);
            Check(check.Big == target.Big && AudioEndian.ConvertOrder(check, a.Big).AsSpan().SequenceEqual(a.Data),
                "Lossless reversal check failed.");
        }
        else
        {
            var pcm = Decode(a, clip.Subsong);
            raw = Pcm(pcm, target);
            var check = new AudioAsset(raw);
            Check(check.Kind == "FSB5" || check.Size == pcm.Size && check.Rate == pcm.Rate && check.Channels == pcm.Channels);
        }
        if (wrap && target.GameFile)
            raw = ArchiveService.Ctr(raw);
        Directory.CreateDirectory(Output);
        string stem = Path.GetFileNameWithoutExtension(path);
        if (stem.Length > 90)
            stem = stem[..90];
        if (bank.Clips.Count > 1 && !target.Bank)
            stem += "-" + (bank.Clips.IndexOf(clip) + 1);
        if (wrap && target.GameFile)
            stem += "-DI";
        for (int i = 0; i < 10000; i++)
        {
            string file = Path.Combine(Output, stem + (i == 0 ? "" : "-" + i) + "." + target.Suffix);
            if (File.Exists(file))
                continue;
            using var f = new FileStream(file, FileMode.CreateNew, FileAccess.Write);
            try
            {
                f.Write(raw);
                f.Flush();
            }
            catch { f.Dispose(); File.Delete(file); throw; }
            return file;
        }
        throw new IOException("Too many output files with this name.");
    }
}
