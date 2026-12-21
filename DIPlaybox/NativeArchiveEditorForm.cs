using System.Text.Json;
using DIPlaybox.Core;

namespace DIPlaybox;

internal sealed class NativeArchiveEditorForm : Form
{
    private ArchiveEditSession? session;
    private readonly bool characterWorkspace;
    private Button? assignedEditor;
    private readonly List<Button> memberButtons = [];
    private readonly List<CharacterCompanion> manualCompanions = [];
    private CharacterCompanionResult? discoveredCompanions;
    private string? relatedGame;
    private readonly bool autoDiscover;
    private readonly string? preferredGameFolder;
    private IEnumerable<CharacterCompanion> RelatedFiles => (discoveredCompanions?.Files ?? []).Concat(manualCompanions)
        .DistinctBy(file => (file.Source.ToUpperInvariant(), file.Member?.ToUpperInvariant()));
    private readonly FileTools tools;
    private readonly TreeView folders = new() { Dock = DockStyle.Fill, HideSelection = false };
    private readonly ListView members = new() { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = true, HideSelection = false };
    private readonly TextBox search = new() { Width = 230, PlaceholderText = "Search internal paths" };
    private readonly ComboBox extension = new() { Width = 125, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly TextBox summary = new() { Dock = DockStyle.Top, Multiline = true, ReadOnly = true, Height = 105, ScrollBars = ScrollBars.Vertical };
    private readonly ListBox fields = new() { Dock = DockStyle.Top, Height = 180, DisplayMember = nameof(ArchiveField.Name), HorizontalScrollbar = true };
    private readonly RichTextBox hex = new() { Dock = DockStyle.Fill, ReadOnly = true, WordWrap = false, Font = new Font("Consolas", 9), DetectUrls = false };
    private readonly TextBox offset = new() { Width = 130, PlaceholderText = "Offset (hex or decimal)" };
    private readonly ToolStripStatusLabel status = new("Open a standard ZIP or indexed archive.");
    private readonly List<Button> editButtons = [];
    private Button? undoButton, redoButton, saveButton;
    private bool refreshing, working;
    private ArchiveValidationReport? validation;
    private string validationScope = "Original";

    public NativeArchiveEditorForm(string? initialPath = null) : this(initialPath, false) { }
    public NativeArchiveEditorForm(string? initialPath, bool characterWorkspace) : this(initialPath, characterWorkspace, null) { }
    public NativeArchiveEditorForm(string? initialPath, bool characterWorkspace, string? initialMember) : this(initialPath, characterWorkspace, initialMember, null) { }
    public NativeArchiveEditorForm(string? initialPath, bool characterWorkspace, string? initialMember, string? gameFolder)
    {
        autoDiscover = characterWorkspace && initialMember == null;
        preferredGameFolder = gameFolder;
        this.characterWorkspace = characterWorkspace;
        Text = characterWorkspace ? "DIPlaybox — Character Asset Workspace" : "DIPlaybox — Native Archive Editor";
        Width = 1450;
        Height = 850;
        MinimumSize = new Size(940, 600);
        StartPosition = FormStartPosition.CenterParent;
        tools = new FileTools(this, SetStatus, Error);
        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(4), WrapContents = true };
        Button Button(string name, Action action, bool edit = false)
        {
            var button = new Button { Text = name, AutoSize = true };
            button.Click += (_, _) => Run(action);
            toolbar.Controls.Add(button);
            if (edit)
                editButtons.Add(button);
            if (name is "Extract selected" or "Export raw record" or "Compare original / staged" or "Replace" or "Remove" or "Rename" or "Add")
                memberButtons.Add(button);
            return button;
        }
        Button(characterWorkspace ? "Open character ZIP" : "Open archive", OpenArchive);
        if (characterWorkspace)
        {
            Button("Find related character files", () => _ = FindRelatedAsync());
            Button("Add external resources", AddExternalResources);
            Button("Texture assets folder", tools.ChooseTextureAssets);
        }
        Button("Validate", () => _ = ValidateAsync());
        Button("Export validation JSON", ExportValidation);
        Button("Extract selected", () => Extract(false));
        Button("Extract all", () => Extract(true));
        Button("Export raw record", ExportRaw);
        Button("Compare original / staged", Compare);
        Button("Preview", () => OpenSelected(false));
        assignedEditor = Button(characterWorkspace ? "Open assigned editor" : "Open native editor", () => OpenSelected(true));
        Button("Specialized OCT / MER editor", () => OpenSelected(true, specialized: true));
        Button("Replace", Replace, true);
        Button("Add", Add, true);
        Button("Remove", Remove, true);
        Button("Rename", Rename, true);
        Button("Rebuild index", () => { session!.RebuildIndex(); RefreshView(); }, true);
        undoButton = Button("Undo", () => { session!.Undo(); RefreshView(); }, true);
        redoButton = Button("Redo", () => { session!.Redo(); RefreshView(); }, true);
        Button("Cancel all", CancelAll, true);
        saveButton = Button(characterWorkspace ? "Save primary ZIP copy" : "Save As", () => _ = SaveAsync(), true);
        toolbar.Controls.Add(search);
        toolbar.Controls.Add(extension);
        extension.Items.Add("All extensions");
        extension.SelectedIndex = 0;

        var columns = characterWorkspace
            ? new[] { ("Name / path", 290), ("Role", 210), ("Assigned editor", 170), ("Source", 165), ("Size", 85), ("Stage", 90) }
            : new[] { ("Name / path", 270), ("Size", 85), ("Packed", 85), ("Method", 80), ("Offset dec / hex", 145), ("CRC32", 85), ("MD5", 180), ("Stage", 90) };
        foreach (var (name, width) in columns)
            members.Columns.Add(name, width);
        var outer = new SplitContainer { Dock = DockStyle.Fill, Width = 1360, SplitterDistance = characterWorkspace ? 265 : 190 };
        var right = new SplitContainer { Dock = DockStyle.Fill, Width = 1100, SplitterDistance = characterWorkspace ? 820 : 650 };
        outer.Panel1.Controls.Add(folders);
        outer.Panel2.Controls.Add(right);
        right.Panel1.Controls.Add(members);
        var go = new Button { Text = "Go to raw offset", AutoSize = true };
        go.Click += (_, _) => Run(GoOffset);
        var nav = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true };
        nav.Controls.AddRange([offset, go]);
        right.Panel2.Controls.Add(hex);
        right.Panel2.Controls.Add(nav);
        right.Panel2.Controls.Add(fields);
        right.Panel2.Controls.Add(summary);
        var bottom = new StatusStrip();
        bottom.Items.Add(status);
        Controls.Add(outer);
        Controls.Add(toolbar);
        Controls.Add(bottom);
        search.TextChanged += (_, _) => RefreshList();
        extension.SelectedIndexChanged += (_, _) => RefreshList();
        folders.AfterSelect += (_, _) => RefreshList();
        members.SelectedIndexChanged += (_, _) => RefreshDetails();
        members.DoubleClick += (_, _) => Run(() => OpenSelected(characterWorkspace));
        fields.SelectedIndexChanged += (_, _) => Run(ShowField);
        FormClosing += (_, e) => { if (working || !MayDiscard()) e.Cancel = true; };
        Shown += async (_, _) => { if (initialPath != null) { await LoadAsync(initialPath); if (initialMember != null && session != null) { search.Text = initialMember; SelectMember(initialMember); } } };
        RefreshButtons();
    }
    private void SetStatus(string text) => status.Text = text;
    private void Error(Exception ex)
    {
        SetStatus(ex.Message);
        MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
    }
    private void Run(Action action)
    {
        if (working)
            return;
        try
        {
            action();
        }
        catch (Exception ex) { Error(ex); }
    }
    private bool MayDiscard() => session?.Dirty != true || MessageBox.Show(this, "Discard staged changes? Saved archive copies remain.", Text,
        MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
    private void OpenArchive()
    {
        if (!MayDiscard())
            return;
        using var dialog = new OpenFileDialog { Filter = "ZIP and Disney Infinity archives|*.zip|All files|*.*" };
        if (dialog.ShowDialog(this) == DialogResult.OK)
            _ = LoadAsync(dialog.FileName);
    }
    private void SelectMember(string name)
    {
        var item = members.Items.Cast<ListViewItem>().FirstOrDefault(i => i.Tag is ArchiveEditEntry entry && entry.Name == name);
        if (item == null)
            return;
        item.Selected = true;
        item.Focused = true;
        item.EnsureVisible();
    }
    private async Task FindRelatedAsync()
    {
        if (session == null)
            return;
        string? game = CharacterCompanions.FindGame(session.Document.PathName) ?? relatedGame ?? preferredGameFolder;
        if (game == null || !Directory.Exists(Path.Combine(game, "assets")))
        {
            using var dialog = new FolderBrowserDialog { Description = "Choose the Disney Infinity installation containing assets" };
            if (dialog.ShowDialog(this) != DialogResult.OK)
                return;
            game = dialog.SelectedPath;
        }
        working = true;
        Enabled = false;
        UseWaitCursor = true;
        try
        {
            await ScanRelatedAsync(game);
        }
        catch (Exception ex) { Error(ex); }
        finally { working = false; Enabled = true; UseWaitCursor = false; RefreshButtons(); }
    }
    private async Task ScanRelatedAsync(string game)
    {
        string primary = Current().Document.PathName;
        SetStatus("Finding associated character assets…");
        var result = await Task.Run(() => CharacterCompanions.Scan(primary, game));
        relatedGame = game;
        discoveredCompanions = result;
        RefreshView();
    }
    private void AddExternalResources()
    {
        if (session == null)
            return;
        using var dialog = new OpenFileDialog { Filter = "All related resources|*.*", Multiselect = true, Title = "Associate external files or companion ZIPs" };
        dialog.InitialDirectory = relatedGame ?? Path.GetDirectoryName(session.Document.PathName);
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;
        foreach (string path in dialog.FileNames)
            if (!path.Equals(session.Document.PathName, StringComparison.OrdinalIgnoreCase))
                manualCompanions.Add(new CharacterCompanion(path, null, "Manually associated resource", new FileInfo(path).Length));
        RefreshView();
    }
    private async Task LoadAsync(string path)
    {
        working = true;
        Enabled = false;
        UseWaitCursor = true;
        try
        {
            var document = await Task.Run(() => new NativeArchiveDocument(path));
            session?.Dispose();
            session = new(document);
            validation = null;
            validationScope = "Original";
            discoveredCompanions = null;
            manualCompanions.Clear();
            relatedGame = null;
            search.Clear();
            Text = (characterWorkspace ? "DIPlaybox — Character Asset Workspace — " : "DIPlaybox — Native Archive Editor — ") + Path.GetFileName(path);
            RefreshView();
            if (autoDiscover)
            {
                string? game = CharacterCompanions.FindGame(path) ?? preferredGameFolder;
                if (game != null && Directory.Exists(Path.Combine(game, "assets")))
                {
                    try
                    {
                        await ScanRelatedAsync(game);
                    }
                    catch (Exception ex) { discoveredCompanions = new([], ["Associated resource lookup failed: " + ex.Message]); RefreshView(); }
                }
            }
        }
        catch (Exception ex)
        {
            validationScope = "Open failure";
            validation = new ArchiveValidationReport("Unresolved", 0, 0, [new("open", ex.Message)], ["Archive opening failed; complete validation unavailable."], StructuralReadComplete: false);
            Error(ex);
        }
        finally { working = false; Enabled = true; UseWaitCursor = false; RefreshButtons(); Run(ShowField); }
    }
    private ArchiveEditEntry[] Selected() => members.SelectedItems.Cast<ListViewItem>().All(x => x.Tag is ArchiveEditEntry)
        ? members.SelectedItems.Cast<ListViewItem>().Select(x => (ArchiveEditEntry)x.Tag!).ToArray() : [];
    private CharacterCompanion? SelectedRelated() => members.SelectedItems.Count == 1 ? members.SelectedItems[0].Tag as CharacterCompanion : null;
    private bool ExternalSelection => characterWorkspace && (folders.SelectedNode?.Tag is RelatedCategory or CharacterCompanion || members.SelectedItems.Cast<ListViewItem>().Any(x => x.Tag is CharacterCompanion));
    private string RelatedSource(CharacterCompanion file)
    {
        if (relatedGame == null)
            return file.Source;
        return Path.GetRelativePath(relatedGame, file.Source);
    }
    private string RelatedLabel(CharacterCompanion file) => file.Member == null ? RelatedSource(file) : $"{Path.GetFileName(file.Source)} / {file.Member}";
    private ArchiveEditEntry One() => Selected().Length == 1 ? Selected()[0] : throw new InvalidOperationException("Select one member.");
    private ArchiveEditSession Current() => session ?? throw new InvalidOperationException("Open an archive first.");
    private void RefreshView()
    {
        if (session == null)
            return;
        refreshing = true;
        folders.BeginUpdate();
        try
        {
            folders.Nodes.Clear();
            var root = new TreeNode(characterWorkspace ? Path.GetFileName(session.Document.PathName) : "/") { Tag = "" };
            folders.Nodes.Add(root);
            if (characterWorkspace)
            {
                foreach (var group in session.Entries.Where(e => !e.Name.EndsWith('/')).GroupBy(e => CharacterFileRole.Describe(e.Name).Category).OrderBy(g => g.Key))
                {
                    var branch = new TreeNode($"{group.Key} ({group.Count()})") { Tag = new CharacterCategory(group.Key) };
                    root.Nodes.Add(branch);
                    foreach (var item in group.OrderBy(e => e.Name))
                        branch.Nodes.Add(new TreeNode(Path.GetFileName(item.Name)) { Tag = item });
                }
                var associated = new TreeNode($"Associated resources ({RelatedFiles.Count()})") { Tag = new RelatedCategory(null) };
                root.Nodes.Add(associated);
                foreach (var group in RelatedFiles.GroupBy(file => file.Category).OrderBy(g => g.Key))
                {
                    var branch = new TreeNode($"{group.Key} ({group.Count()})") { Tag = new RelatedCategory(group.Key) };
                    associated.Nodes.Add(branch);
                    foreach (var file in group.OrderBy(file => file.Name))
                        branch.Nodes.Add(new TreeNode(RelatedLabel(file)) { Tag = file, ToolTipText = file.Source });
                }
                associated.Expand();
            }
            else
            {
                var nodes = new Dictionary<string, TreeNode>(StringComparer.OrdinalIgnoreCase) { [""] = root };
                foreach (var entry in session.Entries)
                {
                    var parts = entry.Name.Split('/');
                    string path = "";
                    var parent = root;
                    for (int i = 0; i < parts.Length - 1; i++)
                    {
                        if (parts[i].Length == 0)
                            continue;
                        path += parts[i] + "/";
                        if (!nodes.TryGetValue(path, out var node))
                        {
                            node = new TreeNode(parts[i]) { Tag = path };
                            parent.Nodes.Add(node);
                            nodes.Add(path, node);
                        }
                        parent = node;
                    }
                    if (parts[^1].Length > 0)
                        parent.Nodes.Add(new TreeNode(parts[^1]) { Tag = entry });
                }
            }
            root.Expand();
            folders.SelectedNode = root;
            extension.Items.Clear();
            extension.Items.Add("All extensions");
            extension.Items.AddRange(session.Entries.Select(e => Path.GetExtension(e.Name)).Concat(RelatedFiles.Select(file => Path.GetExtension(file.Name))).Where(e => e.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Order().Cast<object>().ToArray());
            extension.SelectedIndex = 0;
        }
        finally { folders.EndUpdate(); refreshing = false; }
        RefreshList();
        RefreshButtons();
        RefreshDetails();
    }
    private sealed record CharacterCategory(string Name);
    private sealed record RelatedCategory(string? Name);
    private void RefreshList()
    {
        if (refreshing || session == null)
            return;
        string prefix = folders.SelectedNode?.Tag as string ?? "";
        var category = folders.SelectedNode?.Tag as CharacterCategory;
        var selectedFile = folders.SelectedNode?.Tag as ArchiveEditEntry;
        var relatedCategory = folders.SelectedNode?.Tag as RelatedCategory;
        var selectedRelated = folders.SelectedNode?.Tag as CharacterCompanion;
        bool relatedOnly = relatedCategory != null || selectedRelated != null;
        string ext = extension.SelectedIndex > 0 ? extension.Text : "";
        refreshing = true;
        members.BeginUpdate();
        try
        {
            members.Items.Clear();
            var rows = session.Entries.Where(e => !relatedOnly && (!characterWorkspace || !e.Name.EndsWith('/')) && (category == null || CharacterFileRole.Describe(e.Name).Category == category.Name) && (selectedFile == null || e.Id == selectedFile.Id) && e.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
                e.Name.Contains(search.Text, StringComparison.OrdinalIgnoreCase) &&
                (ext.Length == 0 || Path.GetExtension(e.Name).Equals(ext, StringComparison.OrdinalIgnoreCase)));
            foreach (var entry in rows)
            {
                var original = entry.Original;
                var item = new ListViewItem(entry.Name) { Tag = entry };
                if (characterWorkspace)
                {
                    var role = CharacterFileRole.Describe(entry.Name);
                    item.SubItems.Add(role.Purpose);
                    item.SubItems.Add(role.Editor);
                    item.SubItems.Add(Path.GetFileName(session.Document.PathName));
                    item.SubItems.Add(entry.Size.ToString("N0"));
                }
                else
                {
                    item.SubItems.Add(entry.Size.ToString("N0"));
                    item.SubItems.Add(entry.ReplacementPath == null ? original?.Item.PackedSize.ToString("N0") ?? "" : "Pending");
                    item.SubItems.Add(original?.Item.Method ?? "Deflate");
                    item.SubItems.Add(original == null ? "" : $"{original.LocalOffset} / 0x{original.LocalOffset:X}");
                    item.SubItems.Add(original?.Item.Crc?.ToString("X8") ?? "");
                    item.SubItems.Add(original?.Md5 ?? "");
                }
                item.SubItems.Add(entry.Changed ? original == null ? "Added" : "Modified" : "");
                members.Items.Add(item);
            }
            if (characterWorkspace && category == null && selectedFile == null)
            {
                foreach (var file in RelatedFiles.Where(file => (relatedCategory?.Name == null || file.Category == relatedCategory.Name) &&
                    (selectedRelated == null || file == selectedRelated) && (file.Name.Contains(search.Text, StringComparison.OrdinalIgnoreCase) || file.Source.Contains(search.Text, StringComparison.OrdinalIgnoreCase)) &&
                    (ext.Length == 0 || Path.GetExtension(file.Name).Equals(ext, StringComparison.OrdinalIgnoreCase))))
                {
                    var role = CharacterFileRole.Describe(file.Name);
                    members.Items.Add(new ListViewItem([file.Name, file.Member == null && file.IsArchive ? "Companion archive" : role.Purpose, file.Editor, RelatedSource(file), file.Size?.ToString("N0") ?? "", "External"]) { Tag = file });
                }
            }
        }
        finally { members.EndUpdate(); refreshing = false; }
        if (characterWorkspace && (selectedFile != null || selectedRelated != null) && members.Items.Count == 1)
            members.Items[0].Selected = true;
        RefreshDetails();
        RefreshButtons();
        var retained = session.Entries.Where(e => e.Original != null).Select(e => e.Original!.LocalOffset).ToHashSet();
        SetStatus($"{session.Entries.Count:N0} ZIP members{(characterWorkspace ? $" | {RelatedFiles.Count():N0} external" : "")} | {session.Entries.Count(e => e.Changed)} added/modified | {session.Document.Members.Count(m => !retained.Contains(m.LocalOffset))} removed | {(session.Dirty ? "Pending changes" : "Unchanged")}");
    }
    private void RefreshButtons()
    {
        foreach (var button in editButtons)
            button.Enabled = session?.CanWrite == true;
        if (characterWorkspace)
        {
            if (assignedEditor != null)
                assignedEditor.Enabled = session != null && (Selected().Length == 1 || SelectedRelated() != null);
            foreach (var button in memberButtons)
                if (ExternalSelection)
                    button.Enabled = false;
                else if (!editButtons.Contains(button))
                    button.Enabled = session != null;
        }
        if (undoButton != null)
            undoButton.Enabled = session?.CanUndo == true;
        if (redoButton != null)
            redoButton.Enabled = session?.CanRedo == true;
    }
    private void RefreshDetails()
    {
        if (session == null || refreshing)
            return;
        if (characterWorkspace && ExternalSelection)
        {
            var related = SelectedRelated();
            summary.Text = related == null ? $"Associated resources | {RelatedFiles.Count():N0} external files\r\nSelect a file to open its assigned editor. Each linked archive retains its own save-copy workflow."
                : $"{related.Name}\r\nSource: {related.Source}\r\n{related.Category} | {related.Evidence}\r\nAssigned: {related.Editor} | External resource";
            fields.Items.Clear();
            hex.Text = related == null ? string.Join(Environment.NewLine, discoveredCompanions?.Findings ?? ["Choose Find related character files to locate resources outside the ZIP."]) : related.Source;
            if (assignedEditor != null)
                assignedEditor.Text = related == null ? "Open assigned editor" : "Open " + related.Editor;
            RefreshButtons();
            return;
        }
        var document = session.Document;
        var entry = Selected().Length == 1 ? Selected()[0] : null;
        summary.Text = $"{document.Profile} | {document.Members.Count} original | {session.Entries.Count} staged members\r\n" +
            $"Raw {Convert.ToHexString(document.RawSignature)} → decoded {Convert.ToHexString(document.DecodedSignature)} | Directory 0x{document.DirectoryOffset:X} | EOCD 0x{document.EndOffset:X}\r\n" +
            $"Structure: {document.StructureIssues.Count} issues | {(session.CanWrite ? "Copy writing available" : "Read-only")} | {(validation == null ? "Payload validation pending" : validation.Valid ? validationScope + " validation passed" : validationScope + " validation failed")}\r\n" +
            (entry == null ? "" : $"Original: {entry.Original?.Item.Name ?? "(new)"} {entry.Original?.Item.Size ?? 0:N0} bytes → staged: {entry.Name} {entry.Size:N0} bytes");
        if (characterWorkspace)
        {
            if (entry != null)
            {
                var role = CharacterFileRole.Describe(entry.Name);
                summary.Text = $"{entry.Name}\r\n{role.Category} | {role.Purpose}\r\nAssigned: {role.Editor} (confirmed from contents when opened)\r\n{entry.Size:N0} bytes | {(entry.Changed ? "Staged" : "Original")} | {(session.CanWrite ? "Copy writing available" : "Read-only")}";
            }
            else
                summary.Text = $"{document.Profile} | {session.Entries.Count:N0} members\r\nShared DNA, textures, sound and progression may live in separate archives.\r\nSelect Associated resources to inspect linked assets.";
            if (assignedEditor != null)
            {
                assignedEditor.Text = entry == null ? "Open assigned editor" : "Open " + CharacterFileRole.Describe(entry.Name).Editor;
                assignedEditor.Enabled = entry != null;
            }
        }
        fields.BeginUpdate();
        fields.Items.Clear();
        fields.Items.AddRange(document.Fields(entry?.Original).Cast<object>().ToArray());
        fields.EndUpdate();
        hex.Clear();
        if (fields.Items.Count > 0)
            fields.SelectedIndex = 0;
        RefreshButtons();
    }
    private void ShowField()
    {
        if (session == null || fields.SelectedItem is not ArchiveField field)
            return;
        offset.Text = $"0x{field.Offset:X}";
        int size = (int)Math.Min(256, session.Document.Length - field.Offset);
        RenderHex(field.Offset, session.Document.Raw(field.Offset, size), Math.Min(size, field.Length));
        hex.AppendText($"\r\n{field.Name} | Offset {field.Offset:N0} (0x{field.Offset:X}) | Length {field.Length:N0}\r\n{field.Value}\r\nDecoded field (first 4096 bytes)\r\n" + Convert.ToHexString(session.Document.DecodedRange(field)));
    }
    private void GoOffset()
    {
        if (ExternalSelection)
            return;
        var doc = Current().Document;
        string text = offset.Text.Trim();
        long value = text.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? Convert.ToInt64(text[2..], 16) : long.Parse(text);
        if (value < 0 || value >= doc.Length)
            throw new InvalidDataException("Offset is outside archive.");
        RenderHex(value, doc.Raw(value, (int)Math.Min(256, doc.Length - value)), 0);
    }
    private void RenderHex(long start, byte[] bytes, int highlighted)
    {
        hex.Clear();
        for (int i = 0; i < bytes.Length; i += 16)
        {
            hex.AppendText($"{start + i:X8}  ");
            for (int j = i; j < Math.Min(i + 16, bytes.Length); j++)
            {
                hex.SelectionBackColor = j < highlighted ? Color.LightGoldenrodYellow : hex.BackColor;
                hex.AppendText($"{bytes[j]:X2} ");
            }
            hex.SelectionBackColor = hex.BackColor;
            hex.AppendText("\r\n");
        }
    }
    private async Task ValidateAsync()
    {
        try
        {
            var current = Current();
            working = true;
            Enabled = false;
            UseWaitCursor = true;
            validation = await Task.Run(current.Document.Validate);
            validationScope = "Original";
            SetStatus($"Validated {validation.CheckedMembers}/{validation.Members} members; {validation.Issues.Count} issue(s).");
            RefreshDetails();
            if (!validation.Valid)
                MessageBox.Show(this, string.Join("\r\n", validation.Issues.Take(20).Select(x => x.Code + " " + x.Message)), Text);
        }
        catch (Exception ex) { Error(ex); }
        finally { working = false; Enabled = true; UseWaitCursor = false; }
    }
    private void ExportValidation()
    {
        if (validation == null)
            throw new InvalidOperationException("Run Validate first.");
        using var dialog = new SaveFileDialog { Filter = "JSON|*.json", FileName = "Archive-validation.json" };
        if (dialog.ShowDialog(this) == DialogResult.OK)
            File.WriteAllText(dialog.FileName, JsonSerializer.Serialize(validation, new JsonSerializerOptions { WriteIndented = true }));
    }
    private async void Extract(bool all)
    {
        try
        {
            var current = Current();
            var entries = all ? current.Entries : Selected();
            if (entries.Count == 0)
                return;
            using var dialog = new FolderBrowserDialog();
            if (dialog.ShowDialog(this) != DialogResult.OK)
                return;
            string destination = dialog.SelectedPath;
            working = true;
            Enabled = false;
            UseWaitCursor = true;
            await Task.Run(() => current.Extract(entries, destination));
            SetStatus("Extracted staged member data.");
        }
        catch (Exception ex) { Error(ex); }
        finally { working = false; Enabled = true; UseWaitCursor = false; }
    }
    private void Compare()
    {
        var current = Current();
        var entry = One();
        byte[] staged = current.Read(entry);
        byte[]? original = entry.Original == null ? null : current.Document.Read(entry.Original);
        int firstDifference = 0;
        if (original != null)
            while (firstDifference < Math.Min(original.Length, staged.Length) && original[firstDifference] == staged[firstDifference])
                firstDifference++;
        bool identical = original != null && firstDifference == original.Length && firstDifference == staged.Length;
        string Hash(byte[] bytes) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
        using var dialog = new Form { Text = "Original versus staged", Width = 820, Height = 420, StartPosition = FormStartPosition.CenterParent };
        dialog.Controls.Add(new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Both,
            WordWrap = false,
            Text = $"Original: {entry.Original?.Item.Name ?? "(new member)"}\r\n" +
                $"Size: {original?.Length ?? 0}\r\n" +
                $"SHA256: {(original == null ? "-" : Hash(original))}\r\n" +
                $"\r\n" +
                $"Staged: {entry.Name}\r\n" +
                $"Size: {staged.Length}\r\n" +
                $"SHA256: {Hash(staged)}\r\n" +
                $"{(identical ? "Payload is byte-identical." : $"First differing offset: 0x{firstDifference:X}")}\r\n" +
                $"\r\n" +
                $"Original prefix: {Convert.ToHexString((original ?? []).AsSpan(0, Math.Min(original?.Length ?? 0, 128)))}\r\n" +
                $"Staged prefix: {Convert.ToHexString(staged.AsSpan(0, Math.Min(staged.Length, 128)))}"
        });
        dialog.ShowDialog(this);
    }

    private void ExportRaw()
    {
        var current = Current();
        var entry = One();
        var original = entry.Original ?? throw new InvalidOperationException("No original member record.");
        using var dialog = new SaveFileDialog { FileName = Path.GetFileName(entry.Name) + ".raw", Filter = "Raw local record|*.raw" };
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;
        using var output = new FileStream(dialog.FileName, FileMode.CreateNew, FileAccess.Write);
        current.Document.CopyRaw(output, original.LocalOffset, original.LocalEnd - original.LocalOffset);
    }
    private string? PickFile()
    {
        using var dialog = new OpenFileDialog { Filter = "All files|*.*" };
        return dialog.ShowDialog(this) == DialogResult.OK ? dialog.FileName : null;
    }
    private void Replace()
    {
        var entry = One();
        var path = PickFile();
        if (path != null)
        {
            Current().Replace(entry.Id, path);
            RefreshView();
        }
    }
    private void Add()
    {
        var path = PickFile();
        if (path == null)
            return;
        var name = Prompt("Archive member path", (folders.SelectedNode?.Tag as string ?? "") + Path.GetFileName(path));
        if (name != null)
        {
            Current().Add(name, path);
            RefreshView();
        }
    }
    private void Rename()
    {
        var entry = One();
        var name = Prompt("New internal path", entry.Name);
        if (name != null)
        {
            Current().Rename(entry.Id, name);
            RefreshView();
        }
    }
    private void Remove()
    {
        foreach (var entry in Selected())
            Current().Remove(entry.Id);
        RefreshView();
    }
    private void CancelAll()
    {
        if (MayDiscard())
        {
            Current().CancelAll();
            RefreshView();
        }
    }
    private string? Prompt(string title, string value)
    {
        using var dialog = new Form { Text = title, Width = 560, Height = 145, StartPosition = FormStartPosition.CenterParent };
        var input = new TextBox { Dock = DockStyle.Top, Text = value };
        var ok = new Button { Text = "Apply", Dock = DockStyle.Bottom, DialogResult = DialogResult.OK };
        dialog.Controls.Add(input);
        dialog.Controls.Add(ok);
        dialog.AcceptButton = ok;
        return dialog.ShowDialog(this) == DialogResult.OK ? input.Text : null;
    }
    private async Task SaveAsync()
    {
        try
        {
            var current = Current();
            using var dialog = new SaveFileDialog { Filter = "Archive copy|*.zip|All files|*.*", FileName = Path.GetFileNameWithoutExtension(current.Document.PathName) + ".copy.zip" };
            if (dialog.ShowDialog(this) != DialogResult.OK)
                return;
            working = true;
            Enabled = false;
            UseWaitCursor = true;
            var result = await Task.Run(() => current.SaveAs(dialog.FileName));
            validation = result.Validation;
            validationScope = "Saved copy";
            RefreshDetails();
            SetStatus("Verified archive copy saved. Staged changes retained." + (result.Backup == null ? "" : " Destination backup created."));
            MessageBox.Show(this, $"Saved {result.Destination}\r\nVerified members: {result.Validation.CheckedMembers}" +
                (result.Backup == null ? "" : "\r\nBackup: " + result.Backup), Text);
        }
        catch (Exception ex) { Error(ex); }
        finally { working = false; Enabled = true; UseWaitCursor = false; }
    }
    private async void OpenSelected(bool edit, bool specialized = false)
    {
        try
        {
            if (characterWorkspace && SelectedRelated() is { } related)
            {
                working = true;
                try
                {
                    await tools.OpenCharacterCompanion(related, edit);
                }
                finally { working = false; RefreshButtons(); }
                return;
            }
            var current = Current();
            var entry = One();
            byte[] bytes;
            working = true;
            Enabled = false;
            UseWaitCursor = true;
            try
            {
                bytes = await Task.Run(() => current.Read(entry));
            }
            finally { working = false; Enabled = true; UseWaitCursor = false; }
            var match = NativeFormatRegistry.Probe(bytes.AsSpan(0, Math.Min(bytes.Length, NativeFormatRegistry.ProbeBytes)), bytes.Length, entry.Name);
            Action<byte[]>? stage = current.CanWrite ? data => current.Replace(entry.Id, data) : null;
            if (characterWorkspace && edit && !specialized && Path.GetExtension(entry.Name).Equals(".dnax", StringComparison.OrdinalIgnoreCase) && match.Format?.EditorKind == NativeEditor.Lua)
            {
                using var editor = new CharacterDnaEditorForm(entry.Name, bytes, stage);
                editor.ShowDialog(this);
                RefreshView();
                return;
            }
            if (characterWorkspace && edit && !specialized && match.Format?.Id == "audio" && !Path.GetExtension(entry.Name).Equals(".fev", StringComparison.OrdinalIgnoreCase))
            {
                using var converter = new AudioConverterForm(entry.Name, bytes);
                converter.ShowDialog(this);
                return;
            }
            if (characterWorkspace && edit && !specialized && match.Format?.Id == "table" && entry.ReplacementPath == null && entry.Original != null)
            {
                using var table = new CommaBeefForm(entry.Name, current.Document.Archive, entry.Original.Item);
                table.ShowDialog(this);
                return;
            }
            if (edit && !specialized && match.HasBinaryEvidence && match.Format?.Id == "dct")
            {
                using var editor = new NativeDictionaryEditorForm(entry.Name, bytes, stage, current.Document.Archive);
                editor.ShowDialog(this);
                RefreshView();
                return;
            }
            if (edit && !specialized && match.HasBinaryEvidence && match.Format?.Family == FormatFamily.Tuple)
            {
                using var editor = new UniversalTupleEditorForm(entry.Name, bytes, stage);
                editor.ShowDialog(this);
                RefreshView();
                return;
            }
            if (edit && match.Format?.Id == "oct")
            {
                using var editor = new OctEditorForm(entry.Name, bytes, stage);
                editor.ShowDialog(this);
                RefreshView();
                return;
            }
            if (edit && match.Format?.EditorKind == NativeEditor.Fsb)
            {
                using var editor = new FsbEditorForm(entry.Name, bytes, stage);
                editor.ShowDialog(this);
                RefreshView();
                return;
            }
            if (edit && match.Format?.Id == "mer" && Path.GetExtension(entry.Name).Equals(".mer", StringComparison.OrdinalIgnoreCase))
            {
                using var editor = new MeridianForm(stage);
                editor.LoadGraph(entry.Name, bytes);
                editor.ShowDialog(this);
                RefreshView();
                return;
            }
            if (!(entry.Original == null && match.Format?.Id == "oct") && tools.OpenBytes(entry.Name, bytes, current.Document.Archive, entry.Original?.Item))
                return;
            using var inspector = new NativeFormatInspectorForm();
            inspector.ShowProbe(entry.Name, bytes, bytes.Length);
            inspector.ShowDialog(this);
        }
        catch (Exception ex) { Error(ex); }
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            session?.Dispose();
            session = null;
        }
        base.Dispose(disposing);
    }
}


