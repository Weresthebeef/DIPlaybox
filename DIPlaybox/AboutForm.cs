namespace DIPlaybox;

internal sealed class AboutForm : Form
{
    private sealed record Release(string Version, string Date, string Title, string Notes)
    {
        public override string ToString() => $"v{Version}   —   {Title}";
    }

    private static IEnumerable<Release> ReadHistory()
    {
        using var stream = typeof(AboutForm).Assembly.GetManifestResourceStream("DIPlaybox.CHANGELOG.md");
        if (stream == null)
            yield break;
        using var reader = new StreamReader(stream);
        foreach (string block in reader.ReadToEnd().ReplaceLineEndings("\n").Split("\n## ").Skip(1))
        {
            var lines = block.Trim().Split('\n');
            var fields = lines[0].Split(" | ");
            if (fields.Length != 3 || !Version.TryParse(fields[0], out _))
                continue;
            var notes = string.Join("\r\n\r\n", lines.Skip(1).Where(x => x.StartsWith("- ")).Select(x => "•  " + x[2..]));
            yield return new(fields[0], fields[1], fields[2], notes);
        }
    }

    public AboutForm()
    {
        string version = typeof(AboutForm).Assembly.GetName().Version!.ToString(3);
        Text = "About DIPlaybox";
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimizeBox = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(676, 526);
        MinimumSize = new Size(520, 410);

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 6,
            Padding = new Padding(18, 14, 18, 12)
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int i = 0; i < layout.RowCount; i++)
            layout.RowStyles.Add(i == 4 ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize));
        Controls.Add(layout);
        layout.Controls.Add(new Label
        {
            Text = $"DIPlaybox   v{version}",
            AutoSize = true,
            Font = new Font(Font.FontFamily, 19, FontStyle.Bold)
        }, 0, 0);
        layout.Controls.Add(new Label
        {
            Text = "Disney Infinity archive manager and modding tools",
            AutoSize = true,
            Margin = new Padding(4, 3, 3, 18)
        }, 0, 1);
        var versions = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Dock = DockStyle.Top,
            AccessibleName = "Patch notes by version",
            MaxDropDownItems = 12
        };
        layout.Controls.Add(versions, 0, 2);
        var heading = new Label { AutoSize = true, Margin = new Padding(3, 10, 3, 8), Font = new Font(Font, FontStyle.Bold) };
        layout.Controls.Add(heading, 0, 3);
        var notes = new RichTextBox
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = SystemColors.Window,
            Font = new Font(Font.FontFamily, 10),
            DetectUrls = false,
            AccessibleName = "Patch notes",
            ScrollBars = RichTextBoxScrollBars.Vertical
        };
        layout.Controls.Add(notes, 0, 4);
        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            FlowDirection = FlowDirection.RightToLeft,
            Margin = new Padding(0, 8, 0, 0)
        };
        var close = new Button { Text = "Close", AutoSize = true, DialogResult = DialogResult.Cancel };
        var copy = new Button { Text = "Copy installed version", AutoSize = true };
        var copyNotes = new Button { Text = "Copy patch notes", AutoSize = true };
        buttons.Controls.AddRange([close, copy, copyNotes]);
        layout.Controls.Add(buttons, 0, 5);
        CancelButton = close;
        void Copy(string text)
        {
            try
            {
                Clipboard.SetText(text);
            }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                MessageBox.Show(this, "The clipboard is busy. Please try again.", Text);
            }
        }
        copy.Click += (_, _) => Copy($"DIPlaybox v{version}");
        copyNotes.Click += (_, _) => Copy($"{versions.SelectedItem}\r\n{heading.Text}\r\n\r\n{notes.Text}");
        versions.SelectedIndexChanged += (_, _) =>
        {
            if (versions.SelectedItem is not Release entry)
                return;
            string label = entry.Version == version ? "Installed version" :
                Version.Parse(entry.Version) < new Version(1, 1, 0) ? "Reconstructed milestone" : "Earlier version";
            heading.Text = $"Patch notes   •   {entry.Date}   •   {label}";
            notes.Text = entry.Notes;
            notes.SelectAll();
            notes.SelectionIndent = 10;
            notes.SelectionHangingIndent = 15;
            notes.SelectionRightIndent = 10;
            notes.Select(0, 0);
            notes.ScrollToCaret();
        };
        var history = ReadHistory().ToList();
        int current = history.FindIndex(entry => entry.Version == version);
        if (current < 0)
        {
            history.Insert(0, new Release(version, "Undated", "Current build", "No patch notes supplied for this build."));
            current = 0;
        }
        versions.Items.AddRange(history.ToArray());
        versions.SelectedIndex = current;
    }
}
