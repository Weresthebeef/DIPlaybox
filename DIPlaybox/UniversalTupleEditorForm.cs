using DIPlaybox.Core;

namespace DIPlaybox;

internal sealed class UniversalTupleEditorForm : Form
{
    private readonly Action<byte[]>? stageReplacement;
    private readonly TreeView tree = new() { Dock = DockStyle.Fill, HideSelection = false };
    private readonly ListView records = new()
    {
        Dock = DockStyle.Fill,
        VirtualMode = true,
        FullRowSelect = true,
        View =
        View.Details
    };
    private readonly ListView names = new()
    {
        Dock = DockStyle.Fill,
        VirtualMode = true,
        FullRowSelect = true,
        View =
        View.Details
    };
    private readonly TextBox search = new() { Width = 250, PlaceholderText = "Filter names, pools or type (hex)" };
    private readonly TextBox detail = new()
    {
        Dock = DockStyle.Top,
        Height = 220,
        Multiline = true,
        ReadOnly = true,
        ScrollBars = ScrollBars.Both,
        WordWrap = false
    };
    private readonly RichTextBox hex = new()
    {
        Dock = DockStyle.Fill,
        ReadOnly = true,
        WordWrap = false,
        Font = new Font("Consolas", 10),
        DetectUrls = false
    };
    private readonly TextBox offset = new() { Width = 145, PlaceholderText = "Absolute offset: 0x…" };
    private readonly ToolStripStatusLabel status = new("Open an OCT / MER / MERDEBUG / BENT / BANM / BCT tuple.");
    private readonly Button edit = new() { Text = "Edit values / references", AutoSize = true };
    private readonly Button key = new() { Text = "Edit key reference", AutoSize = true };
    private readonly Button save = new() { Text = "Save tuple copy", AutoSize = true };
    private readonly Button undo = new() { Text = "Undo", AutoSize = true };
    private readonly Button redo = new() { Text = "Redo", AutoSize = true };
    private readonly Button discard = new() { Text = "Discard changes", AutoSize = true };
    private readonly System.Windows.Forms.Timer debounce = new() { Interval = 250 };
    private readonly Dictionary<int, List<NativeTupleRecord>> children = new();
    private NativeTupleRecord[] visible = [];
    private NativeTupleDocument? document;
    private NativeTupleRecord? selected;
    private string sourceName = "";
    private bool staged, refreshing;
    private bool Writable => document?.CanWrite == true &&
        NativeFormatRegistry.ByExtension(sourceName)?.Family == FormatFamily.Tuple &&
        Path.GetExtension(sourceName).ToLowerInvariant() is ".oct" or ".mer" or ".merdebug" or ".bent" or ".banm" or ".bct";

    public UniversalTupleEditorForm(string? name = null, byte[]? bytes = null, Action<byte[]>? stageReplacement = null)
    {
        this.stageReplacement = stageReplacement;
        Text = "DIPlaybox — Universal Tuple Editor";
        Size = new Size(1300, 830);
        MinimumSize = new Size(820, 540);
        StartPosition = FormStartPosition.CenterParent;
        var bar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            Padding = new Padding(5),
            WrapContents =
            true
        };
        var open = new Button { Text = "Open tuple", AutoSize = true, Enabled = stageReplacement == null };
        var validate = new Button { Text = "Validate structure", AutoSize = true };
        var header = new Button { Text = "File header", AutoSize = true };
        if (stageReplacement != null)
            save.Text = "Stage archive replacement";
        bar.Controls.AddRange([open, save, validate, header, edit, key, undo, redo, discard, search]);

        var tabs = new TabControl { Dock = DockStyle.Fill };
        var structureTab = new TabPage("Hierarchy");
        structureTab.Controls.Add(tree);
        var recordTab = new TabPage("All records");
        recordTab.Controls.Add(records);
        var nameTab = new TabPage("Name table");
        nameTab.Controls.Add(names);
        tabs.TabPages.AddRange([structureTab, recordTab, nameTab]);
        foreach (var (title, width) in new[] { ("Index", 65), ("Depth", 55), ("Record name", 200), ("Type", 75),
            ("Offset", 95), ("Count", 75) })
            records.Columns.Add(title, width);
        foreach (var (title, width) in new[] { ("Index", 75), ("Offset", 100), ("Bytes", 65), ("Name", 300) })
            names.Columns.Add(title, width);

        var split = new SplitContainer { Dock = DockStyle.Fill, Width = 1220, SplitterDistance = 610 };
        split.Panel1.Controls.Add(tabs);
        var navigation = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true };
        var go = new Button { Text = "Go to offset", AutoSize = true };
        navigation.Controls.AddRange([offset, go]);
        split.Panel2.Controls.Add(hex);
        split.Panel2.Controls.Add(navigation);
        split.Panel2.Controls.Add(detail);
        var bottom = new StatusStrip();
        bottom.Items.Add(status);
        Controls.Add(split);
        Controls.Add(bar);
        Controls.Add(bottom);

        open.Click += async (_, _) => await Pick();
        save.Click += (_, _) => Run(Save);
        validate.Click += (_, _) => Run(ValidateDocument);
        header.Click += (_, _) => ShowHeader();
        edit.Click += (_, _) => Run(EditValues);
        key.Click += (_, _) => Run(EditKey);
        undo.Click += (_, _) => Run(() => { document!.Undo(); RefreshSelected(); });
        redo.Click += (_, _) => Run(() => { document!.Redo(); RefreshSelected(); });
        discard.Click += (_, _) => Run(() =>
        {
            if (MayDiscard())
            {
                document!.Discard();
                RefreshSelected();
            }
        });
        go.Click += (_, _) => Run(GoOffset);
        search.TextChanged += (_, _) =>
        {
            debounce.Stop();
            debounce.Start();
            if (search.Text.Length > 0)
                tabs.SelectedTab = recordTab;
        };
        debounce.Tick += (_, _) => { debounce.Stop(); RefreshRecords(); };
        records.RetrieveVirtualItem += (_, e) =>
        {
            var record = visible[e.ItemIndex];
            e.Item = new ListViewItem(new[] { record.Index.ToString(), record.Depth.ToString(),
                record.Name, $"0x{record.Type:X3}", $"0x{record.Offset:X}", record.Count.ToString("N0") });
        };
        names.RetrieveVirtualItem += (_, e) =>
        {
            var entry = document!.NameEntries[e.ItemIndex];
            e.Item = new ListViewItem(new[] { entry.Index.ToString(), $"0x{entry.Offset:X}",
                entry.ByteLength.ToString(), entry.Value });
        };
        records.SelectedIndexChanged += (_, _) =>
        {
            if (!refreshing && records.SelectedIndices.Count == 1)
                ShowRecord(visible[records.SelectedIndices[0]]);
        };
        names.SelectedIndexChanged += (_, _) =>
        {
            if (refreshing || document == null || names.SelectedIndices.Count != 1)
                return;
            var entry = document.NameEntries[names.SelectedIndices[0]];
            selected = null;
            detail.Text =
                $"Name table index {entry.Index}          Offset {entry.Offset:N0} (0x{entry.Offset:X})\r\nLength {entry.ByteLength:N0} bytes including NUL\r\n\r\n{entry.Value}\r\nName bytes are preserved; existing record references may be edited.";
            RenderHex(entry.Offset, entry.ByteLength, entry.Offset, entry.ByteLength);
            RefreshButtons();
        };
        tree.BeforeExpand += (_, e) => PopulateChildren(e.Node!);
        tree.AfterSelect += (_, e) =>
        {
            if (!refreshing && e.Node?.Tag is NativeTupleRecord record)
                ShowRecord(record);
        };
        FormClosing += (_, e) => e.Cancel = !MayDiscard();
        if (name != null && bytes != null)
            LoadTuple(name, new NativeTupleDocument(bytes));
        else
            RefreshButtons();
    }

    private void Run(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }
    private bool MayDiscard() => staged || document?.Dirty != true ||
        MessageBox.Show(this, "Discard staged changes? Saved copies remain.", Text, MessageBoxButtons.YesNo,
            MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;

    private async Task Pick()
    {
        if (!MayDiscard())
            return;
        using var dialog = new OpenFileDialog
        {
            Filter =
            "Native tuple files|*.oct;*.mer;*.merdebug;*.bent;*.banm;*.bct|All files|*.*"
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;
        Enabled = false;
        UseWaitCursor = true;
        try
        {
            string path = dialog.FileName;
            var next = await Task.Run(() =>
            {
                using var stream = File.OpenRead(path);
                if (stream.Length > NativeTupleDocument.MaxBytes)
                    throw new InvalidDataException("Tuple inspection limit is 64 MiB.");
                byte[] input = new byte[(int)stream.Length];
                stream.ReadExactly(input);
                return new NativeTupleDocument(input);
            });
            if (!IsDisposed)
                LoadTuple(path, next);
        }
        catch (Exception ex) { if (!IsDisposed) MessageBox.Show(this, ex.Message, Text); }
        finally { if (!IsDisposed) { Enabled = true; UseWaitCursor = false; } }
    }

    private void LoadTuple(string name, NativeTupleDocument next)
    {
        document = next;
        sourceName = name;
        selected = null;
        staged = false;
        children.Clear();
        foreach (var record in next.Records)
        {
            if (!children.TryGetValue(record.ParentIndex, out var list))
                children.Add(record.ParentIndex, list = []);
            list.Add(record);
        }
        refreshing = true;
        tree.BeginUpdate();
        try
        {
            tree.Nodes.Clear();
            if (children.TryGetValue(-1, out var roots))
                foreach (var record in roots)
                    tree.Nodes.Add(Node(record));
            names.VirtualListSize = next.Names.Count;
            search.Clear();
        }
        finally { tree.EndUpdate(); refreshing = false; }
        RefreshRecords();
        ShowHeader();
        RefreshStatus();
    }

    private TreeNode Node(NativeTupleRecord record)
    {
        var node = new TreeNode($"{record.Name} [0x{record.Type:X3}]") { Tag = record };
        if (children.ContainsKey(record.Index))
            node.Nodes.Add(new TreeNode("…"));
        return node;
    }
    private void PopulateChildren(TreeNode node)
    {
        if (node.Tag is not NativeTupleRecord record || node.Nodes.Count != 1 || node.Nodes[0].Tag != null ||
            !children.TryGetValue(record.Index, out var descendants))
            return;
        node.Nodes.Clear();
        foreach (var child in descendants)
            node.Nodes.Add(Node(child));
    }
    private void RefreshRecords()
    {
        if (document == null)
            return;
        string query = search.Text.Trim();
        refreshing = true;
        try
        {
            visible = document.Records.Where(r => query.Length == 0 || r.Name.Contains(query,
                StringComparison.OrdinalIgnoreCase) ||
                r.Pool.Contains(query, StringComparison.OrdinalIgnoreCase) || $"0x{r.Type:X3}".Contains(query,
                    StringComparison.OrdinalIgnoreCase)).ToArray();
            records.VirtualListSize = visible.Length;
            records.Invalidate();
        }
        finally { refreshing = false; }
        RefreshStatus();
    }

    private void RefreshStatus()
    {
        if (document == null)
        {
            RefreshButtons();
            return;
        }
        status.Text = $"{Path.GetFileName(sourceName)} | {(document.BigEndian ? "Big-endian" : "Little-endian")} | " +
            $"{document.Records.Count:N0} records ({visible.Length:N0} visible) | {document.Names.Count:N0} names | " +
            $"{(Writable ? "Fixed-width editing" : "Read-only")} | {(document.Dirty ? "Pending changes" : "Unchanged")}";
        RefreshButtons();
    }
    private void RefreshButtons()
    {
        edit.Enabled = Writable && selected != null && document!.CanEditValues(selected);
        key.Enabled = Writable && selected != null && document!.CanEditKey(selected);
        save.Enabled = Writable;
        undo.Enabled = Writable && document!.CanUndo;
        redo.Enabled = Writable && document!.CanRedo;
        discard.Enabled = document?.Dirty == true;
    }
    private void ShowHeader()
    {
        if (document == null)
            return;
        selected = null;
        detail.Text =
            $"Native tuple header\r\nMagic 0x45017629 | {(document.BigEndian ? "Big-endian" : "Little-endian")} | Version bits 0x{document.VersionBits:X8}\r\n" +
            $"Name table: offset 0x3C, {document.NameTableSize:N0} bytes, {document.Names.Count:N0} entries\r\n" +
            $"Records: offset 0x{NativeTupleDocument.HeaderSize + document.NameTableSize:X}, {document.RecordDataSize:N0} bytes\r\n" +
            $"Declared count {document.DeclaredRecordCount:N0} ({(document.DeclaredRecordCount == 0 ? "zero sentinel" : "explicit")}); parsed {document.Records.Count:N0}\r\n" +
            (Writable ? "Structure validated for fixed-width edits; gameplay semantics still require testing." :
                document.Issues.Count == 0 ? "Unknown subtype; inspection only." : string.Join("\r\n",
                    document.Issues.Take(12))) +
            $"\r\nParsed end: 0x{document.ParsedEnd:X} of 0x{document.Length:X} bytes.";
        RenderHex(0, NativeTupleDocument.HeaderSize, 0, 24);
        RefreshButtons();
    }
    private void ShowRecord(NativeTupleRecord record)
    {
        if (document == null)
            return;
        selected = record;
        uint? keyIndex = document.KeyIndex(record);
        detail.Text =
            $"{record.Name} [index {record.NameIndex}] | record {record.Index:N0} | level {record.Depth} | pool {record.Pool}\r\n" +
            $"Type 0x{record.Type:X3} | {record.Layout.Shape} / {record.Layout.Kind} | keyed: {record.Layout.Keyed}\r\n" +
            $"Record offset {record.Offset:N0} (0x{record.Offset:X}), length {record.Length:N0}\r\n" +
            $"Value offset 0x{record.ValueOffset:X}; {record.Count:N0} elements × {record.Layout.ElementWidth} bytes; count width {record.Layout.CountWidth}\r\n" +
            (keyIndex.HasValue ? $"Key @ 0x{record.KeyOffset:X}: {keyIndex} ({document.Name(keyIndex.Value)})\r\n" : "") +
            $"\r\n{document.Values(record)}\r\n" +
            (record.Layout.Kind == TupleValueKind.Blob ? "Opaque blob: inspection only." : "");
        RenderHex(
            record.Offset,
            Math.Min(256, record.Length),
            record.ValueOffset,
            Math.Min(256, record.Count * record.Layout.ElementWidth)
        );
        RefreshButtons();
    }
    private void RefreshSelected()
    {
        if (selected != null)
            ShowRecord(selected);
        else
            ShowHeader();
        RefreshStatus();
    }

    private void RenderHex(int start, int count, int highlightStart, int highlightLength)
    {
        if (document == null)
            return;
        count = Math.Min(256, Math.Min(count, document.Length - start));
        offset.Text = $"0x{start:X}";
        byte[] current = document.ReadRange(start, count);
        byte[] original = document.ReadRange(start, count, originalBytes: true);
        hex.Clear();
        for (int i = 0; i < count; i += 16)
        {
            hex.AppendText($"{start + i:X8}  ");
            for (int j = i; j < Math.Min(i + 16, count); j++)
            {
                hex.SelectionBackColor = current[j] != original[j] ? Color.LightGreen :
                    start + j >= highlightStart && start + j < highlightStart +
                        highlightLength ? Color.LightGoldenrodYellow : hex.BackColor;
                hex.AppendText($"{current[j]:X2} ");
            }
            hex.SelectionBackColor = hex.BackColor;
            hex.AppendText("\r\n");
        }
        if (!current.AsSpan().SequenceEqual(original))
            hex.AppendText("\r\nOriginal bytes (green values differ)\r\n" + Convert.ToHexString(original));
    }
    private void GoOffset()
    {
        if (document == null)
            return;
        string text = offset.Text.Trim();
        int value = text.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? Convert.ToInt32(text[2..],
            16) : int.Parse(text);
        if (value < 0 || value >= document.Length)
            throw new InvalidDataException("Offset is outside the tuple.");
        RenderHex(value, 256, -1, 0);
    }

    private void EditValues()
    {
        if (!Writable || document == null || selected == null)
            return;
        string instructions = selected.Layout.Kind == TupleValueKind.Name
            ? "Enter existing name-table indices, separated by commas. The Name table tab lists valid indices."
            : "Enter the same number of comma-separated values. Use decimal or explicit 0x raw bits. Array length and element width are fixed.";
        using var dialog = new Form
        {
            Text = $"Edit {selected.Name}",
            Width = 680,
            Height = 330,
            StartPosition = FormStartPosition.CenterParent
        };
        var value = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ScrollBars = ScrollBars.Both,
            Text = document.Values(selected, forEdit: true)
        };
        var apply = new Button { Dock = DockStyle.Bottom, Text = "Apply", Height = 32 };
        var advice = new Label { Dock = DockStyle.Top, Height = 44, Text = instructions };
        apply.Click += (_, _) =>
        {
            try
            {
                document.SetValues(selected, value.Text);
                dialog.DialogResult = DialogResult.OK;
            }
            catch (Exception ex) { MessageBox.Show(dialog, ex.Message, "Invalid value"); }
        };
        dialog.Controls.Add(value);
        dialog.Controls.Add(advice);
        dialog.Controls.Add(apply);
        dialog.ShowDialog(this);
        RefreshSelected();
    }
    private void EditKey()
    {
        if (!Writable || document == null || selected == null)
            return;
        using var dialog = new Form
        {
            Text = "Edit existing name-table key",
            Width = 470,
            Height = 180,
            StartPosition = FormStartPosition.CenterParent
        };
        var value = new NumericUpDown
        {
            Dock = DockStyle.Top,
            Maximum = document.Names.Count - 1,
            Value = document.KeyIndex(selected)!.Value
        };
        var label = new Label { Dock = DockStyle.Fill, Text = document.Name((uint)value.Value) };
        value.ValueChanged += (_, _) => label.Text = document.Name((uint)value.Value);
        var apply = new Button { Dock = DockStyle.Bottom, Text = "Apply", DialogResult = DialogResult.OK };
        dialog.Controls.Add(label);
        dialog.Controls.Add(value);
        dialog.Controls.Add(apply);
        dialog.AcceptButton = apply;
        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            document.SetKey(selected, (uint)value.Value);
            RefreshSelected();
        }
    }
    private void ValidateDocument()
    {
        if (document == null)
            return;
        if (Writable)
        {
            _ = document.Export();
            MessageBox.Show(
            this,
            "Record layout and name references validated. Asset semantics still require game testing.",
            Text
        );
        }
        else
        {
            ShowHeader();
            MessageBox.Show(this, "Inspection only. Review the header and validation issues.", Text);
        }
    }
    private void Save()
    {
        if (!Writable || document == null)
            return;
        if (stageReplacement != null)
        {
            stageReplacement(document.Export());
            staged = true;
            DialogResult = DialogResult.OK;
            return;
        }
        string extension = Path.GetExtension(sourceName);
        using var dialog = new SaveFileDialog
        {
            Filter = $"Tuple copy|*{extension}|All files|*.*",
            DefaultExt =
            extension.TrimStart('.'),
            FileName = Path.GetFileNameWithoutExtension(sourceName) + ".copy" + extension,
            OverwritePrompt = false
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;
        document.SaveCopy(dialog.FileName);
        status.Text = "Validated copy saved. Original and undo history retained.";
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing)
            debounce.Dispose();
        base.Dispose(disposing);
    }
}
