using System.Buffers.Binary;
using System.Text;

namespace DIPlaybox.Core;

internal sealed class FsbPcmBank
{
    private const int HeaderSize = 60;
    private const ulong OffsetMask = 0x7ffffffUL << 7;
    private static readonly int[] Rates = [4000, 8000, 11000, 11025, 16000, 22050, 24000, 32000, 44100, 48000, 96000];
    private readonly byte[] bytes;
    private readonly int dataStart;
    public bool IsMpeg
    {
        get;
    }
    public record Sample(string Name, int Rate, int Channels, int Frames, int Offset, ulong Mode,
        int HeaderOffset, int LoopOffset, bool CanReplace);
    public record Replacement(byte[] Data, int Frames);
    public IReadOnlyList<Sample> Samples
    {
        get;
    }

    public FsbPcmBank(byte[] bytes)
    {
        this.bytes = bytes;
        if (bytes.Length < 4)
            throw new InvalidDataException("The file is too short to contain an FSB header.");
        var magic = bytes.AsSpan(0, 4);
        if (!magic.SequenceEqual("FSB5"u8))
        {
            string format = magic.SequenceEqual("FSB4"u8) ? "FSB4" :
                magic.SequenceEqual("FSB3"u8) ? "FSB3" : "an unrecognized format";
            throw new InvalidDataException($"Detected {format}. This editor requires an FSB5 bank.");
        }
        if (bytes.Length < HeaderSize)
            throw new InvalidDataException("The FSB5 header is incomplete.");
        int version = Read(4);
        int codec = Read(24);
        if (version != 1 || codec is not (2 or 11))
        {
            string codecName = codec switch
            {
                2 => "PCM16",
                11 => "MPEG",
                12 => "CELT",
                15 => "Vorbis",
                _ => $"codec ID {codec}"
            };
            throw new InvalidDataException($"Detected FSB5 version {version}, {codecName}. This editor supports version 1 PCM16 and MPEG.");
        }
        IsMpeg = codec == 11;
        if (Read(32) != 0)
            throw new InvalidDataException("This bank uses FSB5 flags that the editor does not support.");
        int count = Read(8), headers = Read(12), names = Read(16), data = Read(20);
        if (count <= 0 || headers < count * 8L || names < count * 4L || data < 0 ||
            HeaderSize + (long)headers + names + data != bytes.Length)
            throw new InvalidDataException("Unsupported FSB5 sample headers, name table, or bank size.");
        int namesStart = HeaderSize + headers;
        dataStart = namesStart + names;
        var samples = new List<Sample>(count);
        int cursor = HeaderSize;
        for (int i = 0; i < count; i++)
        {
            if (cursor > namesStart - 8)
                throw new InvalidDataException("Incomplete FSB5 sample header.");
            int headerOffset = cursor;
            ulong mode = BinaryPrimitives.ReadUInt64LittleEndian(bytes.AsSpan(cursor));
            cursor += 8;
            int rateIndex = (int)(mode >> 1 & 15);
            int channels = (int)(mode >> 5 & 3) + 1;
            int frames = (int)(mode >> 34);
            long offset = ((long)(mode >> 7 & 0x7ffffff)) * 32;
            int nameOffset = Read(namesStart + i * 4);
            if (rateIndex >= Rates.Length || channels > 2 || frames <= 0 || offset >= data ||
                (!IsMpeg && offset + frames * channels * 2L > data) ||
                (i == 0 ? offset != 0 : IsMpeg ? offset <= samples[^1].Offset :
                    offset < samples[^1].Offset + samples[^1].Frames * samples[^1].Channels * 2L) ||
                nameOffset < count * 4 || nameOffset >= names)
                throw new InvalidDataException($"Unsupported or invalid FSB5 sample {i + 1}.");
            int loopOffset = -1;
            bool canReplace = true;
            bool more = (mode & 1) != 0;
            while (more)
            {
                if (cursor > namesStart - 4)
                    throw new InvalidDataException("Incomplete FSB5 metadata header.");
                uint chunk = (uint)Read(cursor);
                cursor += 4;
                int size = (int)((chunk >> 1) & 0xffffff);
                if (size > namesStart - cursor)
                    throw new InvalidDataException("Incomplete FSB5 metadata.");
                if (chunk >> 25 == 3 && size == 8 && loopOffset < 0 &&
                    Read(cursor) >= 0 && Read(cursor) <= Read(cursor + 4) && Read(cursor + 4) < frames)
                    loopOffset = cursor;
                else
                    canReplace = false;
                cursor += size;
                more = (chunk & 1) != 0;
            }
            var nameBytes = bytes.AsSpan(namesStart + nameOffset, names - nameOffset);
            int terminator = nameBytes.IndexOf((byte)0);
            if (terminator < 0)
                throw new InvalidDataException("Unterminated FSB5 sample name.");
            samples.Add(new Sample(Encoding.UTF8.GetString(nameBytes[..terminator]), Rates[rateIndex], channels,
                frames, (int)offset, mode, headerOffset, loopOffset, canReplace));
        }
        if (cursor != namesStart)
            throw new InvalidDataException("Unexpected bytes in the sample header table.");
        Samples = samples;
    }

    private int Read(int offset) => BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(offset));

    public byte[] GetPcm(int index)
    {
        var sample = Samples[index];
        return bytes.AsSpan(dataStart + sample.Offset, sample.Frames * sample.Channels * 2).ToArray();
    }

    public byte[] GetMpeg(int index, Replacement? replacement)
    {
        var sample = Samples[index];
        var payload = replacement == null
            ? bytes.AsSpan(dataStart + sample.Offset, SampleEnd(index) - sample.Offset)
            : replacement.Data.AsSpan();
        return FsbMpeg.ConvertFramePacking(payload, sample.Rate, sample.Channels, fromBank: true,
            expectedFrames: replacement?.Frames ?? sample.Frames).Data;
    }

    private int SampleEnd(int index) => index + 1 < Samples.Count
        ? Samples[index + 1].Offset : bytes.Length - dataStart;

    public byte[] Rebuild(IReadOnlyDictionary<int, Replacement> replacements)
    {
        using var output = new MemoryStream();
        output.Write(bytes, 0, dataStart);
        var header = bytes.AsSpan(0, dataStart).ToArray();
        for (int i = 0; i < Samples.Count; i++)
        {
            var sample = Samples[i];
            long offset = (output.Position - dataStart) / 32;
            if (offset > 0x7ffffff)
                throw new InvalidDataException("The rebuilt bank exceeds the FSB5 offset limit.");
            ulong mode = (sample.Mode & ~OffsetMask) | ((ulong)offset << 7);
            if (replacements.TryGetValue(i, out var replacement))
            {
                if (!sample.CanReplace || replacement.Data.Length == 0 ||
                    replacement.Frames <= 0 || replacement.Frames >= 1L << 30)
                    throw new InvalidDataException($"Unsupported replacement for {sample.Name}.");
                mode = (mode & ((1UL << 34) - 1)) | ((ulong)replacement.Frames << 34);
                if (sample.LoopOffset >= 0)
                {
                    int loopStart = (int)((long)Read(sample.LoopOffset) * replacement.Frames / sample.Frames);
                    long oldEndExclusive = Read(sample.LoopOffset + 4) + 1L;
                    int loopEnd = (int)((oldEndExclusive * replacement.Frames - 1) / sample.Frames);
                    BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(sample.LoopOffset), loopStart);
                    BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(sample.LoopOffset + 4), loopEnd);
                }
                output.Write(replacement.Data);
                int padding = (-replacement.Data.Length) & 31;
                output.Write(new byte[padding]);
            }
            else
            {
                output.Write(bytes, dataStart + sample.Offset, SampleEnd(i) - sample.Offset);
            }
            BinaryPrimitives.WriteUInt64LittleEndian(header.AsSpan(sample.HeaderOffset), mode);
        }
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(20), checked((int)(output.Length - dataStart)));
        output.Position = 0;
        output.Write(header);
        var result = output.ToArray();
        _ = new FsbPcmBank(result);
        return result;
    }
}
