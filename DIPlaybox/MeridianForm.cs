using DIPlaybox.Core;

namespace DIPlaybox;

internal sealed class MeridianForm : Form
{
    readonly TextBox filter = new()
    {
        Dock = DockStyle.Top,
        PlaceholderText = "Search node type, name or field"
    };
    readonly ListBox list = new()
    {
        Dock = DockStyle.Fill,
        HorizontalScrollbar = true
    };
    readonly TextBox details = new()
    {
        Dock = DockStyle.Fill,
        Multiline = true,
        ReadOnly = true,
        ScrollBars = ScrollBars.Both,
        WordWrap = false
    };
    readonly ComboBox value = new()
    {
        Dock = DockStyle.Top
    };
    readonly Button apply = new()
    {
        Dock = DockStyle.Top,
        Text = "Apply reference",
        Height = 32
    };
    readonly Button save = new()
    {
        Text = "Save copy…",
        AutoSize = true,
        Enabled = false
    };
    MeridianDocument? doc;
    string file = "";
    public MeridianForm(Action<byte[]>? stageReplacement = null)
    {
        Text = "Meridian Editor";
        Width = 1080;
        Height = 690;
        StartPosition = FormStartPosition.CenterParent;
        var open = new Button
        {
            Text = "Open MER…",
            AutoSize = true
        };
        if (stageReplacement != null)
        {
            open.Enabled = false;
            save.Text = "Stage archive replacement";
        }

        var bar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true
        };
        bar.Controls.AddRange([
                open,
                save,
                new Label {
                    Text =
                        "Edit locator names or choose a SoundDialog cue from this graph. Other fields are read-only.",
                    AutoSize = true,
                    Padding = new Padding(4, 7, 0, 0)
                }
            ]);
        var split = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Width = 1040,
            SplitterDistance = 520
        };
        split.Panel1.Controls.Add(list);
        split.Panel1.Controls.Add(filter);
        split.Panel2.Controls.Add(details);
        split.Panel2.Controls.Add(apply);
        split.Panel2.Controls.Add(value);
        Controls.Add(split);
        Controls.Add(bar);
        filter.TextChanged += (_, _) => RefreshRows();
        list.SelectedIndexChanged += (_, _) => ShowRow();
        FormClosing += (_, e) => e.Cancel = !Discard();
        open.Click += (_, _) => Run(() =>
        {
            using var pick = new OpenFileDialog
            {
                Filter = "Meridian graph|*.mer"
            };
            if (!Discard() || pick.ShowDialog(this) != DialogResult.OK)
                return;
            using var stream = File.OpenRead(pick.FileName);
            if (stream.Length > OctDocument.MaxBytes)
                throw new InvalidDataException("64 MiB limit.");
            var bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
            LoadGraph(pick.FileName, bytes);
        });
        apply.Click += (_, _) => Run(() =>
        {
            if (doc == null || list.SelectedItem is not MeridianDocument.Row row)
                return;
            doc.Set(row, value.Text);
            RefreshRows(row);
        });
        save.Click += (_, _) => Run(() =>
        {
            if (doc == null)
                return;
            if (stageReplacement != null)
            {
                var payload = doc.Export();
                stageReplacement(payload);
                LoadGraph(file, payload);
                DialogResult = DialogResult.OK;
                return;
            }

            using var pick = new SaveFileDialog
            {
                Filter = "Meridian graph|*.mer",
                DefaultExt = "mer",
                FileName = Path.GetFileNameWithoutExtension(file) + ".copy.mer",
                OverwritePrompt = false
            };
            if (pick.ShowDialog(this) != DialogResult.OK)
                return;
            if (!pick.FileName.EndsWith(".mer", StringComparison.OrdinalIgnoreCase) || File.Exists(pick.FileName))
                throw new IOException("Choose a new .mer filename.");
            var bytes = doc.Export();
            using (var stream = new FileStream(pick.FileName, FileMode.CreateNew, FileAccess.Write))
                stream.Write(bytes);
            LoadGraph(pick.FileName, bytes);
        });
        ShowRow();
    }

    bool Discard() => doc?.Dirty != true || MessageBox.Show(this, "Discard applied changes?", Text,
        MessageBoxButtons.YesNo) == DialogResult.Yes;
    void Run(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Meridian Editor");
        }
    }

    public void LoadGraph(string path, byte[] bytes)
    {
        doc = new MeridianDocument(bytes);
        file = Path.GetFileName(path);
        save.Enabled = true;
        filter.Clear();
        RefreshRows();
    }

    void RefreshRows(MeridianDocument.Row? selected = null)
    {
        if (doc == null)
            return;
        list.BeginUpdate();
        list.Items.Clear();
        foreach (var r in doc.Rows)
            if ($"{r} {doc.Value(r)} {r.Details}".Contains(filter.Text, StringComparison.OrdinalIgnoreCase))
                list.Items.Add(r);
        list.EndUpdate();
        if (list.Items.Count > 0)
            list.SelectedIndex = selected == null ? 0 : Math.Max(0, list.Items.IndexOf(selected));
        Text = $"Meridian Editor — {file} {(doc.Dirty ? "*" : "")}  ({list.Items.Count}/{doc.Rows.Count})";
        ShowRow();
    }

    void ShowRow()
    {
        details.Clear();
        value.Items.Clear();
        value.Text = "";
        apply.Enabled = value.Enabled = false;
        if (doc == null || list.SelectedItem is not MeridianDocument.Row r)
            return;
        details.Text = $"Original node {r}\r\n\r\n{r.Details}";
        if (r.Offset < 0)
            return;
        value.DropDownStyle = r.Locator ? ComboBoxStyle.DropDown : ComboBoxStyle.DropDownList;
        if (!r.Locator)
            value.Items.AddRange(doc.Cues.Keys.ToArray());
        value.Text = doc.Value(r);
        apply.Enabled = value.Enabled = true;
    }
}
