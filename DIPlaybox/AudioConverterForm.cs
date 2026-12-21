using DIPlaybox.Core;
using System.Diagnostics;
using static DIPlaybox.Core.AudioConvert;

namespace DIPlaybox;

internal sealed class AudioConverterForm : Form
{
    readonly TextBox source = new()
    {
        ReadOnly = true,
        Dock = DockStyle.Fill,
        PlaceholderText = "Choose an extracted audio file"
    };
    readonly Label format = new()
    {
        AutoSize = true
    }, media = new()
    {
        AutoSize = true
    }, help = new()
    {
        AutoSize = true,
        MaximumSize = new Size(640, 0)
    };
    readonly ComboBox streams = new()
    {
        Dock = DockStyle.Fill,
        DropDownStyle = ComboBoxStyle.DropDownList,
        MaxDropDownItems = 14
    };
    readonly ComboBox targets = new()
    {
        Dock = DockStyle.Fill,
        DropDownStyle = ComboBoxStyle.DropDownList
    };
    readonly CheckBox wrap = new()
    {
        Text = "Apply Disney Infinity file encryption",
        AutoSize = true,
        Enabled = false
    };
    readonly Button save = new()
    {
        Text = "Encode / Save",
        AutoSize = true,
        Enabled = false,
        Padding = new Padding(10, 4, 10, 4)
    };
    readonly TextBox status = new()
    {
        ReadOnly = true,
        Multiline = true,
        Height = 58,
        Dock = DockStyle.Top,
        ScrollBars = ScrollBars.Vertical
    };
    AudioAsset? asset;
    bool busy;
    public AudioConverterForm() : this(null, null)
    {
    }

    public AudioConverterForm(string? initialName, byte[]? initialBytes)
    {
        Text = "DI Playbox — Audio Converter";
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(760, 580);
        MinimumSize = new Size(660, 510);
        AutoScroll = true;
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 2,
            Padding = new Padding(16)
        };
        layout.ColumnStyles.Add(new(SizeType.Percent, 100));
        layout.ColumnStyles.Add(new(SizeType.AutoSize));
        Controls.Add(layout);
        void Row(Control c, Control? right = null)
        {
            int i = layout.RowCount++;
            c.Margin = new Padding(3, 5, 3, 5);
            layout.Controls.Add(c, 0, i);
            if (right == null)
                layout.SetColumnSpan(c, 2);
            else
                layout.Controls.Add(right, 1, i);
        }

        Label Heading(string s) => new()
        {
            Text = s,
            AutoSize = true,
            Font = new Font(Font, FontStyle.Bold)
        };
        var browse = new Button
        {
            Text = "Browse…",
            AutoSize = true
        };
        var folder = new Button
        {
            Text = "Open output folder",
            AutoSize = true
        };
        Row(Heading("Source file"));
        Row(source, browse);
        Row(format);
        Row(Heading("Stream or bank entry"));
        Row(streams);
        Row(media);
        Row(Heading("Destination format"));
        Row(targets);
        Row(wrap);
        Row(help);
        Row(new TextBox { Text = Output, ReadOnly = true, Dock = DockStyle.Fill }, folder);
        Row(save);
        Row(status);
        browse.Click += async (_, _) =>
        {
            using var pick = new OpenFileDialog
            {
                Filter =
                    "All files (including PS4 hashes)|*.*|Audio and sound banks|*.wem;*.wav;*.fsb;*.bnk;*.dbnk;*.flac;*.ogg"
            };
            if (pick.ShowDialog(this) != DialogResult.OK)
                return;
            await OpenSource(pick.FileName, null);
        };
        streams.SelectedIndexChanged += (_, _) =>
        {
            save.Enabled = false;
            targets.Items.Clear();
            wrap.Enabled = false;
            help.Text = "";
            if (asset == null || streams.SelectedItem is not AudioAsset.Clip c)
                return;
            AudioAsset? a = null;
            try
            {
                a = asset.Select(c);
                media.Text = a == asset ? "" : a.Info;
            }
            catch (Exception ex)
            {
                media.Text = ex.Message;
            }

            foreach (var t in Options(asset, a))
                targets.Items.Add(t);
            if (targets.Items.Count > 0)
                targets.SelectedIndex = 0;
        };
        targets.SelectedIndexChanged += (_, _) =>
        {
            if (targets.SelectedItem is not Target t)
                return;
            wrap.Enabled = t.GameFile;
            wrap.Checked = t.GameFile && asset?.Wrapped == true;
            help.Text =
                t.Bank ? "Converts the whole v8 bank. Cross-platform conversion requires compatible Vorbis clips." : t.Direct ? "Keeps compressed packets and metadata. The destination must support this codec." : "Encodes one mono or stereo stream. PCM output omits loop points, event links and bank metadata. Check game compatibility before replacing assets.";
            save.Enabled = true;
        };
        save.Click += async (_, _) =>
        {
            if (asset is not { } a || streams.SelectedItem is not AudioAsset.Clip c ||
                targets.SelectedItem is not Target t)
                return;
            string path = source.Text;
            bool encrypted = wrap.Checked;
            await Run("Encoding and verifying…", async () =>
            {
                string file = await Task.Run(() => Save(path, a, c, t, encrypted));
                status.Text = "Saved " + file;
            });
        };
        folder.Click += async (_, _) => await Run(status.Text, () =>
        {
            Directory.CreateDirectory(Output);
            Process.Start(new ProcessStartInfo(Output) { UseShellExecute = true });
            return Task.CompletedTask;
        });
        FormClosing += (_, e) => e.Cancel = busy;
        if (initialName != null && initialBytes != null)
            Shown += async (_, _) => await OpenSource(initialName, initialBytes);
    }

    private async Task OpenSource(string name, byte[]? bytes)
    {
        await Run("Reading header…", async () =>
        {
            asset = null;
            streams.Items.Clear();
            targets.Items.Clear();
            source.Text = name;
            format.Text = media.Text = help.Text = "";
            wrap.Checked = wrap.Enabled = save.Enabled = false;
            var a = await Task.Run(() => bytes == null ? AudioAsset.Open(name) : new AudioAsset(bytes));
            asset = a;
            format.Text = a.Info + (a.Wrapped ? " • DI encrypted" : " • plain");
            streams.BeginUpdate();
            try
            {
                streams.Items.AddRange(a.Clips.ToArray());
            }
            finally
            {
                streams.EndUpdate();
            }

            status.Text =
                a.Clips.Count == 0 ? "No embedded media. Browse for the corresponding stream file." : "Choose a destination format.";
            if (a.Clips.Count > 0)
                streams.SelectedIndex = 0;
        });
    }

    async Task Run(string message, Func<Task> work)
    {
        if (busy)
            return;
        busy = true;
        UseWaitCursor = true;
        Controls[0].Enabled = false;
        status.Text = message;
        try
        {
            await work();
        }
        catch (Exception ex)
        {
            status.Text = ex.Message;
        }
        finally
        {
            busy = false;
            Controls[0].Enabled = true;
            UseWaitCursor = false;
        }
    }
}
