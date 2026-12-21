using System.Diagnostics;
using DIPlaybox.Core;

namespace DIPlaybox;

internal sealed class FsbEditorForm : Form
{
    private readonly ListBox samples = new() { Dock = DockStyle.Fill, AllowDrop = true };
    private readonly Label status = new() { Dock = DockStyle.Bottom, Height = 34 };
    private readonly Dictionary<int, FsbPcmBank.Replacement> replacements = [];
    private FsbPcmBank? bank;
    private string? source;
    private bool converting;
    private readonly Action<byte[]>? stageReplacement;
    private readonly System.Media.SoundPlayer player = new();

    public FsbEditorForm(string? name = null, byte[]? bytes = null, Action<byte[]>? stageReplacement = null)
    {
        this.stageReplacement = stageReplacement;
        Text = "DIPlaybox — FSB5 Editor";
        ClientSize = new Size(740, 500);
        MinimumSize = new Size(550, 350);
        StartPosition = FormStartPosition.CenterParent;
        AllowDrop = true;
        status.Text = "Open or drop a PCM16 or MPEG FSB5 bank. Drop a replacement WAV or MP3 onto its sample.";
        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true };
        if (stageReplacement == null)
            AddButton(toolbar, "Open FSB", (_, _) =>
        {
            using var picker = new OpenFileDialog { Filter = "FSB sound banks|*.fsb" };
            if (picker.ShowDialog(this) == DialogResult.OK)
                OpenBank(picker.FileName);
        });
        AddButton(toolbar, "Replace selected audio", async (_, _) =>
        {
            using var picker = new OpenFileDialog { Filter = "Supported audio|*.wav;*.mp3|WAV audio|*.wav|MP3 audio|*.mp3" };
            if (samples.SelectedIndex >= 0 && picker.ShowDialog(this) == DialogResult.OK)
                await Replace(samples.SelectedIndex, picker.FileName);
        });
        AddButton(toolbar, "Clear replacement", (_, _) =>
        {
            if (!converting && replacements.Remove(samples.SelectedIndex))
                RefreshSamples(samples.SelectedIndex);
        });
        AddButton(toolbar, stageReplacement == null ? "Save rebuilt FSB" : "Stage archive replacement", (_, _) => SaveBank());
        Controls.Add(samples);
        Controls.Add(status);
        Controls.Add(toolbar);
        DragEnter += CheckDrop;
        samples.DragEnter += CheckDrop;
        DragDrop += HandleDrop;
        samples.DragDrop += HandleDrop;
        samples.MouseDoubleClick += async (_, args) =>
        {
            int index = samples.IndexFromPoint(args.Location);
            if (args.Button == MouseButtons.Left && index >= 0)
                await PlaySample(index);
        };
        FormClosed += (_, _) => StopPlayback();
        FormClosing += (_, args) => args.Cancel = converting ||
            (replacements.Count > 0 && !ConfirmDiscard());
        if (bytes != null)
        {
            bank = new FsbPcmBank(bytes);
            source = name;
            RefreshSamples(0);
        }
    }

    private static void AddButton(Control toolbar, string title, EventHandler action)
    {
        var button = new Button { Text = title, AutoSize = true };
        button.Click += action;
        toolbar.Controls.Add(button);
    }

    private static bool IsReplacementAudio(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".wav" or ".mp3";

    private void CheckDrop(object? sender, DragEventArgs args)
    {
        if (!converting && args.Data?.GetData(DataFormats.FileDrop) is string[] { Length: 1 } files)
        {
            string extension = Path.GetExtension(files[0]);
            if (stageReplacement == null && extension.Equals(".fsb", StringComparison.OrdinalIgnoreCase) ||
                (bank != null && IsReplacementAudio(files[0])))
                args.Effect = DragDropEffects.Copy;
        }
    }

    private async void HandleDrop(object? sender, DragEventArgs args)
    {
        if (converting || args.Data?.GetData(DataFormats.FileDrop) is not string[] { Length: 1 } files)
            return;
        if (Path.GetExtension(files[0]).Equals(".fsb", StringComparison.OrdinalIgnoreCase))
        {
            if (stageReplacement == null)
                OpenBank(files[0]);
            return;
        }
        int index = sender == samples
            ? samples.IndexFromPoint(samples.PointToClient(new Point(args.X, args.Y)))
            : samples.SelectedIndex;
        if (index >= 0 && IsReplacementAudio(files[0]))
            await Replace(index, files[0]);
    }

    private bool ConfirmDiscard() => MessageBox.Show(this, "Discard the staged replacements?", Text,
        MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;

    private void OpenBank(string path)
    {
        if (converting || (replacements.Count > 0 && !ConfirmDiscard()))
            return;
        try
        {
            StopPlayback();
            bank = new FsbPcmBank(File.ReadAllBytes(path));
            source = path;
            replacements.Clear();
            RefreshSamples(0);
        }
        catch (Exception error) { ShowError(error.Message); }
    }

    private void RefreshSamples(int selected)
    {
        if (bank == null)
            return;
        samples.BeginUpdate();
        samples.Items.Clear();
        for (int i = 0; i < bank.Samples.Count; i++)
        {
            var sample = bank.Samples[i];
            string state = replacements.TryGetValue(i, out var replacement)
                ? $" → {replacement.Frames} frames (staged)" : "";
            samples.Items.Add($"{i + 1}. {sample.Name}   |   {sample.Rate:N0} Hz   |   {sample.Channels} ch   |   {sample.Frames} frames{state}");
        }
        samples.SelectedIndex = selected;
        samples.EndUpdate();
        status.Text = $"{Path.GetFileName(source)} · {(bank.IsMpeg ? "MPEG" : "PCM16")} · {bank.Samples.Count} samples · {replacements.Count} staged replacements";
    }

    private async Task Replace(int index, string path)
    {
        if (bank == null || converting || index < 0 || index >= bank.Samples.Count)
            return;
        converting = true;
        status.Text = $"Converting {Path.GetFileName(path)} with FFmpeg…";
        try
        {
            var sample = bank.Samples[index];
            if (!sample.CanReplace)
                throw new InvalidDataException("This sample uses metadata the editor cannot safely update.");
            string[] input = ["-i", path, "-map", "0:a:0"];
            if (bank.IsMpeg)
            {
                string bitrate = sample.Rate < 32000 ? "48k" : sample.Rate == 32000 ? "64k" : "96k";
                var raw = await ConvertAudio(input, sample,
                    ["-c:a", "libmp3lame", "-b:a", bitrate, "-write_xing", "0", "-id3v2_version", "0", "-f", "mp3"]);
                var (packed, frames) = FsbMpeg.ConvertFramePacking(raw, sample.Rate, sample.Channels, fromBank: false);
                replacements[index] = new FsbPcmBank.Replacement(packed, frames);
            }
            else
            {
                var pcm = await ConvertAudio(input, sample, ["-c:a", "pcm_s16le", "-f", "s16le"]);
                replacements[index] = new FsbPcmBank.Replacement(pcm, pcm.Length / (sample.Channels * 2));
            }
            RefreshSamples(index);
        }
        catch (System.ComponentModel.Win32Exception)
        {
            RefreshSamples(index);
            ShowError("FFmpeg is required. Add ffmpeg.exe to PATH, then reopen DIPlaybox.");
        }
        catch (Exception error) { RefreshSamples(index); ShowError(error.Message); }
        finally { converting = false; }
    }

    private async Task PlaySample(int index)
    {
        if (bank == null || converting)
            return;
        converting = true;
        try
        {
            StopPlayback();
            var sample = bank.Samples[index];
            bool staged = replacements.TryGetValue(index, out var replacement);
            var pcm = bank.IsMpeg
                ? await ConvertAudio(["-f", "mp3", "-i", "pipe:0"], sample,
                    ["-c:a", "pcm_s16le", "-f", "s16le"], bank.GetMpeg(index, replacement))
                : replacement?.Data ?? bank.GetPcm(index);
            var wave = new MemoryStream(44 + pcm.Length);
            player.Stream = wave;
            using (var writer = new BinaryWriter(wave, System.Text.Encoding.ASCII, leaveOpen: true))
            {
                writer.Write("RIFF"u8);
                writer.Write(36 + pcm.Length);
                writer.Write("WAVEfmt "u8);
                writer.Write(16);
                writer.Write((short)1);
                writer.Write((short)sample.Channels);
                writer.Write(sample.Rate);
                writer.Write(sample.Rate * sample.Channels * 2);
                writer.Write((short)(sample.Channels * 2));
                writer.Write((short)16);
                writer.Write("data"u8);
                writer.Write(pcm.Length);
                writer.Write(pcm);
            }
            wave.Position = 0;
            player.Play();
            status.Text = $"Previewing {sample.Name} ({(staged ? "replacement" : "original")})";
        }
        catch (Exception error) { StopPlayback(); ShowError(error.Message); }
        finally { converting = false; }
    }

    private static async Task<byte[]> ConvertAudio(string[] input, FsbPcmBank.Sample sample,
        string[] output, byte[]? inputBytes = null)
    {
        var start = new ProcessStartInfo("ffmpeg")
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardInput = inputBytes != null,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var arg in new[] { "-nostdin", "-v", "error", "-xerror" }.Concat(input).Concat(
            ["-ar", sample.Rate.ToString(System.Globalization.CultureInfo.InvariantCulture), "-ac",
             sample.Channels.ToString(System.Globalization.CultureInfo.InvariantCulture)]).Concat(output).Append("pipe:1"))
            start.ArgumentList.Add(arg);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start FFmpeg.");
        var errors = process.StandardError.ReadToEndAsync();
        using var result = new MemoryStream();
        Task read = process.StandardOutput.BaseStream.CopyToAsync(result);
        if (inputBytes != null)
        {
            try
            {
                await process.StandardInput.BaseStream.WriteAsync(inputBytes);
            }
            finally { process.StandardInput.Close(); }
        }
        await read;
        await process.WaitForExitAsync();
        if (process.ExitCode != 0 || result.Length == 0)
            throw new InvalidDataException($"FFmpeg could not convert the audio. {await errors}");
        return result.ToArray();
    }

    private void StopPlayback()
    {
        player.Stop();
        var stream = player.Stream;
        player.Stream = null;
        stream?.Dispose();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            StopPlayback();
            player.Dispose();
        }
        base.Dispose(disposing);
    }

    private void SaveBank()
    {
        if (bank == null || converting || replacements.Count == 0)
            return;
        if (stageReplacement != null)
        {
            try
            {
                var data = bank.Rebuild(replacements);
                _ = new FsbPcmBank(data);
                stageReplacement(data);
                replacements.Clear();
                DialogResult = DialogResult.OK;
            }
            catch (Exception ex) { ShowError(ex.Message); }
            return;
        }
        using var picker = new SaveFileDialog
        {
            Filter = "FSB sound banks|*.fsb",
            DefaultExt = "fsb",
            FileName = Path.GetFileNameWithoutExtension(source) + "_rebuilt.fsb"
        };
        if (picker.ShowDialog(this) != DialogResult.OK)
            return;
        try
        {
            if (string.Equals(Path.GetFullPath(picker.FileName), Path.GetFullPath(source!), StringComparison.OrdinalIgnoreCase))
                throw new IOException("Choose a separate output file for the rebuilt bank.");
            var result = bank.Rebuild(replacements);
            var rebuilt = new FsbPcmBank(result);
            string temp = picker.FileName + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllBytes(temp, result);
                File.Move(temp, picker.FileName, overwrite: true);
            }
            finally { File.Delete(temp); }
            bank = rebuilt;
            source = picker.FileName;
            replacements.Clear();
            RefreshSamples(samples.SelectedIndex);
            status.Text = $"Saved {Path.GetFileName(source)} with recalculated sample offsets and lengths.";
        }
        catch (Exception error) { ShowError(error.Message); }
    }

    private void ShowError(string message) =>
        MessageBox.Show(this, message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
}
