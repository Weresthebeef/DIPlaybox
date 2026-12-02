using DIPlaybox.Core;
using System.Text;

namespace DIPlaybox;

/// <summary>
/// Bytecode-native Lua 5.1 string constant editor. Preserves all instruction
/// words and unmodified data. No luac/unluac required for this workflow.
/// </summary>
public sealed class LuaBytecodeStringsForm : Form
{
    private readonly DataGridView grid = new()
    {
        Dock = DockStyle.Fill, ReadOnly = true, SelectionMode = DataGridViewSelectionMode.FullRowSelect,
        MultiSelect = false, AllowUserToAddRows = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None
    };
    private readonly TextBox filter = new() { Width = 260, PlaceholderText = "Filter bytecode constants..." };
    private readonly TextBox ciphertext = new() { Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Vertical };
    private readonly TextBox cleartext = new() { Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Vertical };
    private readonly Label status = new() { Dock = DockStyle.Bottom, Height = 26, Padding = new Padding(6) };
    private readonly ComboBox profile = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 255 };
    private string? inputFile;
    private byte[]? original;
    private IReadOnlyList<Lua51StringEditor.Entry> entries = Array.Empty<Lua51StringEditor.Entry>();
    private readonly Dictionary<int, byte[]> pending = new();

    public LuaBytecodeStringsForm(string? initialFile = null)
    {
        Text = "DI Playbox — Native Lua 5.1 Bytecode String Editor";
        Width = 1200; Height = 790; StartPosition = FormStartPosition.CenterParent;
        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 44, AutoScroll = true, WrapContents = false };
        AddButton(bar, "Open compiled Lua", (_, _) => PickOpen());
        AddButton(bar, "Replace selected constant", (_, _) => ReplaceSelected());
        AddButton(bar, "Export patched bytecode", (_, _) => Export());
        AddButton(bar, "Clear changes", (_, _) => { pending.Clear(); Render(); });
        bar.Controls.Add(filter);
        filter.TextChanged += (_, _) => Render();
        bar.Controls.Add(new Label { Text = "String encryption: ", AutoSize = true, Padding = new Padding(4, 7, 0, 0) });
        profile.Items.Add("DI3 research codec (experimental)");
        profile.Items.Add("DI2 (not verified)");
        profile.SelectedIndex = 0;
        bar.Controls.Add(profile);

        grid.Columns.Add("Offset", "Offset");
        grid.Columns.Add("Proto", "Function");
        grid.Columns.Add("Index", "Constant #");
        grid.Columns.Add("Bytes", "Bytes");
        grid.Columns.Add("Value", "String preview");
        grid.Columns[0].Width = 95;
        grid.Columns[1].Width = 125;
        grid.Columns[2].Width = 90;
        grid.Columns[3].Width = 65;
        grid.Columns[4].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
        grid.SelectionChanged += (_, _) => ShowSelection();

        var detail = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
        detail.RowStyles.Add(new RowStyle(SizeType.Percent, 48));
        detail.RowStyles.Add(new RowStyle(SizeType.Percent, 48));
        detail.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        detail.Controls.Add(Pane("Raw Lua string bytes (hexadecimal or quoted Lua literal). Editable.", ciphertext), 0, 0);
        detail.Controls.Add(Pane("Readable value (decrypt/modify then encrypt).", cleartext), 0, 1);
        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
        AddButton(actions, "Decrypt selected bytes", (_, _) => DecodeSelected());
        AddButton(actions, "Encrypt readable text", (_, _) => EncodeText());
        detail.Controls.Add(actions, 0, 2);

        var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, SplitterDistance = 380 };
        split.Panel1.Controls.Add(grid);
        split.Panel2.Controls.Add(detail);
        Controls.Add(split); Controls.Add(status); Controls.Add(bar);
        status.Text = "Edit only string constants; no Lua compiler or Java required. Back up originals. DI2 crypto is NOT verified.";
        if (!string.IsNullOrEmpty(initialFile)) Shown += (_, _) => LoadFile(initialFile);
    }

    private static Control Pane(string caption, Control editor)
    {
        var panel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(3) };
        var label = new Label { Text = caption, Dock = DockStyle.Top, Height = 24 };
        panel.Controls.Add(editor); panel.Controls.Add(label);
        return panel;
    }
    private static void AddButton(Control control, string label, EventHandler clicked)
    {
        var button = new Button { Text = label, AutoSize = true, Height = 29 };
        button.Click += clicked;
        control.Controls.Add(button);
    }

    private void PickOpen()
    {
        using var dialog = new OpenFileDialog { Filter = "Compiled Lua|*.lua;*.luac|All files|*.*" };
        if (dialog.ShowDialog(this) == DialogResult.OK) LoadFile(dialog.FileName);
    }
    private void LoadFile(string path)
    {
        try
        {
            byte[] raw = File.ReadAllBytes(path);
            var found = Lua51StringEditor.Inspect(raw);
            inputFile = path; original = raw; entries = found; pending.Clear();
            Render();
            status.Text = $"Loaded {Path.GetFileName(path)}: {found.Count:N0} string constants, {raw.Length:N0} bytes. Original protected.";
        }
        catch (Exception ex) { Error(ex); }
    }
    private Lua51StringEditor.Entry? Selected()
    {
        if (grid.SelectedRows.Count != 1 || grid.SelectedRows[0].Tag is not Lua51StringEditor.Entry e) return null;
        return e;
    }
    private void Render()
    {
        int? keep = Selected()?.ConstantOffset;
        grid.Rows.Clear();
        foreach (var e in entries)
        {
            byte[] bytes = pending.TryGetValue(e.ConstantOffset, out var patch) ? patch : e.Value;
            string preview = Encoding.Latin1.GetString(bytes).Replace("\0", "·").Replace("\r", "\\r").Replace("\n", "\\n");
            if (filter.TextLength != 0 && !preview.Contains(filter.Text, StringComparison.OrdinalIgnoreCase)
                && !e.Prototype.Contains(filter.Text, StringComparison.OrdinalIgnoreCase)) continue;
            int row = grid.Rows.Add($"0x{e.ConstantOffset:X8}", e.Prototype, e.Index, bytes.Length,
                (pending.ContainsKey(e.ConstantOffset) ? "* " : "") + preview[..Math.Min(preview.Length, 150)]);
            grid.Rows[row].Tag = e;
            if (keep == e.ConstantOffset) grid.Rows[row].Selected = true;
        }
        status.Text = $"{entries.Count:N0} string constants | {pending.Count:N0} staged changes. Export writes a separate bytecode file.";
    }

    private void ShowSelection()
    {
        var entry = Selected();
        if (entry == null) return;
        byte[] value = pending.TryGetValue(entry.ConstantOffset, out var patch) ? patch : entry.Value;
        ciphertext.Text = Convert.ToHexString(value);
        cleartext.Clear();
    }
    private void ReplaceSelected()
    {
        var entry = Selected();
        if (entry == null) { MessageBox.Show(this, "Select a Lua constant first."); return; }
        try
        {
            byte[] raw = GatewayStringCodec.ParseCiphertext(ciphertext.Text);
            if (raw.AsSpan().SequenceEqual(entry.Value)) pending.Remove(entry.ConstantOffset);
            else pending[entry.ConstantOffset] = raw;
            Render();
        }
        catch (Exception ex) { Error(ex); }
    }
    private void DecodeSelected()
    {
        if (profile.SelectedIndex != 0) { MessageBox.Show(this, "DI2 encryption has not been established."); return; }
        try
        {
            byte[] raw = GatewayStringCodec.ParseCiphertext(ciphertext.Text);
            cleartext.Text = GatewayStringCodec.Describe(GatewayStringCodec.Decrypt(raw));
        }
        catch (Exception ex) { Error(ex); }
    }
    private void EncodeText()
    {
        if (profile.SelectedIndex != 0) { MessageBox.Show(this, "DI2 encryption has not been established."); return; }
        try { ciphertext.Text = Convert.ToHexString(GatewayStringCodec.EncryptString(cleartext.Text)); }
        catch (Exception ex) { Error(ex); }
    }
    private void Export()
    {
        if (original == null || inputFile == null) { MessageBox.Show(this, "Open a Lua file first."); return; }
        if (pending.Count == 0) { MessageBox.Show(this, "No changes staged."); return; }
        using var dialog = new SaveFileDialog
        {
            FileName = Path.GetFileNameWithoutExtension(inputFile) + "_patched.lua",
            Filter = "Compiled Lua|*.lua;*.luac|All files|*.*",
            OverwritePrompt = true
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        if (Path.GetFullPath(dialog.FileName).Equals(Path.GetFullPath(inputFile), StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show(this, "The original compiled Lua file cannot be overwritten."); return;
        }
        try
        {
            byte[] patched = Lua51StringEditor.Replace(original, pending);
            File.WriteAllBytes(dialog.FileName, patched);
            status.Text = $"Patched {pending.Count} bytecode constants. Output: {dialog.FileName}. Not tested in game.";
            MessageBox.Show(this, "Saved compiled bytecode without external Lua tools.\r\n"
                + "All original instruction words and untouched constants were preserved.\r\n"
                + "This does NOT establish game compatibility or validate DI2 encryption.", "Export complete");
        }
        catch (Exception ex) { Error(ex); }
    }
    private void Error(Exception ex) =>
        MessageBox.Show(this, ex.Message, "Native Lua bytecode editor", MessageBoxButtons.OK, MessageBoxIcon.Error);
}
