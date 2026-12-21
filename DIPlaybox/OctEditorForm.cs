using DIPlaybox.Core;

namespace DIPlaybox;

internal sealed class OctEditorForm : Form
{
    private const string Guide = """
        Use this experimental editor with supported Disney Infinity 2.0 and 3.0 .oct scene files.
        Open a loose file here, or select an OCT in the archive browser and choose
        Files Toolbox > Edit Selected OCT.

        1. Expand the record tree and select a field. The details show its record type and file offset.
        2. Click Edit Numeric Value. Enter the same number of values, separated by commas. Use a decimal point.
        3. Click Save OCT Copy and choose a new filename. Saving with no edits makes an identical copy.

        The editor preserves the source byte order, headers, string table, and unedited bytes. It edits supported
        numeric values in place, including small float arrays. Strings, raw buffers, and the tree structure are read-only.
        The editor cannot infer what a field means. Use known fields backed by your own comparisons or research.

        Test an unchanged copy first. Then change one known value and repeat the same load test.
        Keep the original asset and any textures, materials, and mesh buffers it references. To test in-game,
        use the original asset name and relative path through a working loose override or a rebuilt archive copy,
        depending on how the game loads the asset. This editor saves the OCT file to a separate location.
        Game compatibility depends on the asset, platform, and edit. Verify the result in a test install or mod.
        """;

    private readonly TreeView tree = new() { Dock = DockStyle.Fill, HideSelection = false };
    private readonly TextBox details = new() { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical };
    private readonly Button edit = new() { Text = "Edit Numeric Value", AutoSize = true, Enabled = false };
    private readonly Button save = new() { Text = "Save OCT Copy", AutoSize = true, Enabled = false };
    private readonly ToolStripStatusLabel status = new("Open an OCT file to begin.");
    private OctDocument? document;
    private string sourceName = "scene.oct";
    private bool dirty;
    private readonly Action<byte[]>? stageReplacement;

    public OctEditorForm(string? name = null, byte[]? bytes = null, Action<byte[]>? stageReplacement = null)
    {
        this.stageReplacement = stageReplacement;
        Text = "DI Playbox — Experimental OCT Editor";
        Width = 1050;
        Height = 700;
        StartPosition = FormStartPosition.CenterParent;
        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(6) };
        var open = new Button { Text = "Open OCT", AutoSize = true };
        if (stageReplacement != null)
        {
            open.Enabled = false;
            save.Text = "Stage archive replacement";
        }
        var help = new Button { Text = "What this editor does", AutoSize = true };
        toolbar.Controls.AddRange(new Control[] { open, save, edit, help });
        var split = new SplitContainer { Dock = DockStyle.Fill };
        split.Panel1.Controls.Add(tree);
        split.Panel2.Controls.Add(details);
        var bottom = new StatusStrip();
        bottom.Items.Add(status);
        Controls.Add(split);
        Controls.Add(toolbar);
        Controls.Add(bottom);
        Shown += (_, _) => split.SplitterDistance = split.ClientSize.Width * 44 / 100;
        details.Text = Guide;
        tree.AfterSelect += (_, _) => ShowRecord();
        open.Click += (_, _) => PickOct();
        save.Click += (_, _) => SaveCopy();
        edit.Click += (_, _) => EditRecord();
        help.Click += (_, _) => ShowGuide();
        FormClosing += (_, args) => args.Cancel = !MayDiscard();
        if (name != null && bytes != null)
            LoadOct(name, bytes);
    }

    private bool MayDiscard() => !dirty || MessageBox.Show(this,
        "Discard changes since the last saved copy?", Text, MessageBoxButtons.YesNo,
        MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;

    private void PickOct()
    {
        using var dialog = new OpenFileDialog { Filter = "Octane scene (*.oct)|*.oct" };
        if (dialog.ShowDialog(this) != DialogResult.OK || !MayDiscard())
            return;
        try
        {
            using var stream = File.OpenRead(dialog.FileName);
            if (stream.Length > OctDocument.MaxBytes)
                throw new InvalidDataException("OCT limit is 64 MiB.");
            var bytes = new byte[(int)stream.Length];
            stream.ReadExactly(bytes);
            LoadOct(dialog.FileName, bytes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void LoadOct(string name, byte[] bytes)
    {
        var next = new OctDocument(bytes);
        var parents = new TreeNode[64];
        tree.BeginUpdate();
        try
        {
            tree.Nodes.Clear();
            foreach (var record in next.Records)
            {
                var node = new TreeNode(string.IsNullOrEmpty(record.Label) ? record.Name : $"{record.Name} — {record.Label}") { Tag = record };
                if (record.Depth == 0)
                    tree.Nodes.Add(node);
                else
                    parents[record.Depth - 1].Nodes.Add(node);
                parents[record.Depth] = node;
            }
        }
        finally { tree.EndUpdate(); }
        document = next;
        sourceName = Path.GetFileName(name);
        dirty = false;
        save.Enabled = true;
        tree.Nodes[0].Expand();
        tree.SelectedNode = tree.Nodes[0];
        ShowRecord();
        status.Text = $"{sourceName} | {(next.BigEndian ? "Big-endian" : "Little-endian")} | {next.Records.Count:N0} records";
    }

    private void ShowRecord()
    {
        var record = tree.SelectedNode?.Tag as OctRecord;
        edit.Enabled = document != null && record?.Editable == true;
        if (record == null || document == null)
            return;
        details.Text = $"{record.Name}\r\nOffset 0x{record.Offset:X}   Type 0x{record.Type:X}   Depth {record.Depth}\r\n"
            + (record.Label.Length > 0 ? record.Label + "\r\n" : "")
            + (record.Editable ? "\r\n" + document.Values(record) : $"\r\nRead-only record. {record.Count:N0} stored value(s).");
    }

    private void EditRecord()
    {
        if (document == null || tree.SelectedNode?.Tag is not OctRecord record || !record.Editable)
            return;
        using var dialog = new Form { Text = $"Edit {record.Name}", Width = 640, Height = 260, StartPosition = FormStartPosition.CenterParent };
        var value = new TextBox { Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Vertical, Text = document.Values(record) };
        var apply = new Button { Dock = DockStyle.Bottom, Text = "Apply", Height = 32 };
        apply.Click += (_, _) =>
        {
            try
            {
                if (document.SetValues(record, value.Text))
                {
                    dirty = true;
                    status.Text = $"Edited {record.Name} at 0x{record.Offset:X}. Save an OCT copy to test it.";
                }
                dialog.DialogResult = DialogResult.OK;
            }
            catch (FormatException ex) { MessageBox.Show(dialog, ex.Message, "Invalid value"); }
        };
        dialog.Controls.Add(value);
        dialog.Controls.Add(apply);
        dialog.ShowDialog(this);
        ShowRecord();
    }

    private void SaveCopy()
    {
        if (document == null)
            return;
        if (stageReplacement != null)
        {
            try
            {
                stageReplacement(document.Export());
                dirty = false;
                DialogResult = DialogResult.OK;
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, Text); }
            return;
        }
        using var dialog = new SaveFileDialog
        {
            Filter = "Octane scene (*.oct)|*.oct",
            DefaultExt = "oct",
            FileName = Path.GetFileNameWithoutExtension(sourceName) + ".copy.oct",
            OverwritePrompt = false
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;
        try
        {
            document.WriteCopy(dialog.FileName);
            dirty = false;
            status.Text = "Saved " + dialog.FileName;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void ShowGuide()
    {
        using var dialog = new Form
        {
            Text = "Using the Experimental OCT Editor",
            Width = 750,
            Height = 490,
            StartPosition = FormStartPosition.CenterParent
        };
        dialog.Controls.Add(new TextBox
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            Multiline = true,
            ScrollBars = ScrollBars.Vertical,
            Text = Guide.ReplaceLineEndings("\r\n")
        });
        dialog.ShowDialog(this);
    }
}
