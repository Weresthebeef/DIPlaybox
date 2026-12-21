using DIPlaybox.Core;

namespace DIPlaybox;

internal sealed class NativeDictionaryEditorForm : Form
{
    private readonly Action<byte[]>? stage;
    private readonly ListView rows = new()
    {
        Dock = DockStyle.Fill,
        View = View.Details,
        VirtualMode = true,
        FullRowSelect = true,
        MultiSelect = false
    };
    private readonly TextBox filter = new()
    {
        Width = 240,
        PlaceholderText = "Filter hash, key or translation"
    };
    private readonly TextBox translation = new()
    {
        Dock = DockStyle.Fill,
        Multiline = true,
        ScrollBars = ScrollBars.Both,
        AcceptsReturn = true,
        WordWrap = false
    };
    private readonly Label details = new()
    {
        Dock = DockStyle.Top,
        AutoSize = true
    };
    private readonly ToolStripStatusLabel status = new();
    private readonly Button apply = new()
    {
        Text = "Apply translation",
        AutoSize = true
    };
    private readonly Button save = new()
    {
        Text = "Save dictionary copy",
        AutoSize = true
    };
    private readonly Button undo = new()
    {
        Text = "Undo",
        AutoSize = true
    };
    private readonly Button redo = new()
    {
        Text = "Redo",
        AutoSize = true
    };
    private NativeDictionaryDocument? document;
    private readonly List<NativeDictionaryDocument> companions = [];
    private Dictionary<uint, string> names = [];
    private DctEntry[] visible = [];
    private DctEntry? selected;
    private string source = "", displayedTranslation = "";
    private bool saved, loading;
    public NativeDictionaryEditorForm(
        string? name = null,
        byte[]? bytes = null,
        Action<byte[]>? stage = null,
        ArchiveService? archive = null
    )
    {
        this.stage = stage;
        Text = "DIPlaybox — Localization Dictionary Editor";
        Size = new Size(1120, 760);
        MinimumSize = new Size(780, 500);
        StartPosition = FormStartPosition.CenterParent;
        var toolbar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            Padding = new Padding(6),
            WrapContents = true
        };
        Button open = new()
        {
            Text = "Open DCT",
            AutoSize = true,
            Enabled = stage == null
        };
        Button ids = new()
        {
            Text = "Load stringids",
            AutoSize = true
        };
        Button validate = new()
        {
            Text = "Validate",
            AutoSize = true
        };
        Button discard = new()
        {
            Text = "Discard changes",
            AutoSize = true
        };
        if (stage != null)
            save.Text = "Stage archive replacement";
        toolbar.Controls.AddRange([open, ids, save, validate, undo, redo, discard, filter]);
        rows.Columns.Add("Hash", 100);
        rows.Columns.Add("Key name", 220);
        rows.Columns.Add("Translation", 300);
        var split = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Width = 1050,
            SplitterDistance = 560
        };
        split.Panel1.Controls.Add(rows);
        var editPanel = new Panel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(6)
        };
        apply.Dock = DockStyle.Bottom;
        editPanel.Controls.Add(translation);
        editPanel.Controls.Add(apply);
        editPanel.Controls.Add(details);
        split.Panel2.Controls.Add(editPanel);
        var bottom = new StatusStrip();
        bottom.Items.Add(status);
        Controls.Add(split);
        Controls.Add(toolbar);
        Controls.Add(bottom);
        rows.RetrieveVirtualItem += (_, e) =>
        {
            var entry = visible[e.ItemIndex];
            e.Item = new ListViewItem([
                    entry.Hash.ToString("X8"),
                    names.GetValueOrDefault(entry.Hash, "#" + entry.Hash.ToString("x8")),
                    document!.Value(entry.Hash)
                ]);
        };
        rows.SelectedIndexChanged += (_, _) =>
        {
            if (!loading)
                Run(() =>
                {
                    ApplyDraft();
                    SelectRow();
                });
        };
        filter.TextChanged += (_, _) => Run(() =>
        {
            ApplyDraft();
            RefreshRows();
        });
        apply.Click += (_, _) => Run(() =>
        {
            if (selected != null)
            {
                ApplyDraft();
                RefreshRows(selected.Hash);
            }
        });
        undo.Click += (_, _) => Run(() =>
        {
            ApplyDraft();
            document!.Undo();
            saved = false;
            RefreshRows(selected?.Hash);
        });
        redo.Click += (_, _) => Run(() =>
        {
            ApplyDraft();
            document!.Redo();
            saved = false;
            RefreshRows(selected?.Hash);
        });
        discard.Click += (_, _) => Run(() =>
        {
            document?.Discard();
            RefreshRows(selected?.Hash);
        });
        validate.Click += (_, _) => Run(() =>
        {
            if (document?.CanWrite == true)
            {
                document.Export();
                status.Text = "Validated dictionary and reconstruction.";
            }
        });
        save.Click += (_, _) => Run(Save);
        open.Click += (_, _) => Run(() =>
        {
            if (!MayClose())
                return;
            using var dialog = new OpenFileDialog
            {
                Filter = "Dictionary (*.dct)|*.dct|All files|*.*"
            };
            if (dialog.ShowDialog(this) == DialogResult.OK)
                LoadDocument(
                    dialog.FileName,
                    FileTools.Read(null, null, dialog.FileName, NativeDictionaryDocument.MaxBytes),
                    null
                );
        });
        ids.Click += (_, _) => Run(() =>
        {
            if (document == null)
                return;
            using var dialog = new OpenFileDialog
            {
                Filter = "String IDs (*.dct)|*.dct|All files|*.*",
                Multiselect = true
            };
            if (dialog.ShowDialog(this) != DialogResult.OK)
                return;
            foreach (string path in dialog.FileNames)
                companions.Add(new NativeDictionaryDocument(FileTools.Read(null, null, path,
                    NativeDictionaryDocument.MaxBytes)));
            ResolveNames();
            RefreshRows(selected?.Hash);
        });
        FormClosing += (_, e) =>
        {
            if (!MayClose())
                e.Cancel = true;
        };
        if (bytes != null && name != null)
            LoadDocument(name, bytes, archive);
        else
            RefreshRows();
    }

    private void LoadDocument(string name, byte[] bytes, ArchiveService? archive)
    {
        var parsed = new NativeDictionaryDocument(bytes);
        document = parsed;
        source = name;
        companions.Clear();
        saved = false;
        if (archive != null)
        {
            string folder = Path.GetDirectoryName(name.Replace('/', Path.DirectorySeparatorChar)) ?? "";
            foreach (var item in archive.Items.Where(i => (Path.GetDirectoryName(i.Name.Replace('/',
                Path.DirectorySeparatorChar)) ?? "").Equals(folder, StringComparison.OrdinalIgnoreCase) &&
                IsIds(i.Name)))
                TryCompanion(() => FileTools.Read(archive, item, item.Name, NativeDictionaryDocument.MaxBytes));
        }
        else if (File.Exists(name))
            foreach (string path in Directory.EnumerateFiles(Path.GetDirectoryName(Path.GetFullPath(name))!,
                "stringids*.dct"))
                TryCompanion(() => FileTools.Read(null, null, path, NativeDictionaryDocument.MaxBytes));
        ResolveNames();
        RefreshRows();
    }

    private static bool IsIds(string path) => Path.GetFileName(path).StartsWith("stringids",
        StringComparison.OrdinalIgnoreCase) && Path.GetExtension(path).Equals(".dct",
        StringComparison.OrdinalIgnoreCase);
    private void TryCompanion(Func<byte[]> read)
    {
        try
        {
            companions.Add(new NativeDictionaryDocument(read()));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or System.Text.DecoderFallbackException or UnauthorizedAccessException)
        {
        }
    }

    private void ResolveNames() => names = document!.ResolveNames(companions);
    private void RefreshRows(uint? selection = null)
    {
        loading = true;
        string query = filter.Text.Trim();
        visible = document?.Entries.Where(e => query.Length == 0 || e.Hash.ToString("X8").Contains(query,
            StringComparison.OrdinalIgnoreCase) || names.GetValueOrDefault(e.Hash, "").Contains(query,
            StringComparison.OrdinalIgnoreCase) || document.Value(e.Hash).Contains(query,
            StringComparison.OrdinalIgnoreCase)).ToArray() ?? [];
        rows.SelectedIndices.Clear();
        rows.VirtualListSize = visible.Length;
        rows.Invalidate();
        if (selection.HasValue)
        {
            int index = Array.FindIndex(visible, e => e.Hash == selection);
            if (index >= 0)
                rows.SelectedIndices.Add(index);
        }

        loading = false;
        SelectRow();
        status.Text =
            document == null ? "Open a binary DICT v0x2000 dictionary." : $"{visible.Length:N0} / {document.Entries.Count:N0} entries | {names.Count:N0} named | Seed {document.Seed:X8} | " + (document.CanWrite ? (document.Dirty ? "Edited" : "Validated") : "Inspection only: noncanonical layout");
    }

    private void SelectRow()
    {
        selected = rows.SelectedIndices.Count == 0 ? null : visible[rows.SelectedIndices[0]];
        translation.Text = selected == null ? "" : document!.Value(selected.Hash);
        displayedTranslation = translation.Text;
        bool writable = document?.CanWrite == true;
        translation.ReadOnly = !writable || selected == null;
        apply.Enabled = writable && selected != null;
        save.Enabled = writable;
        undo.Enabled = writable && document!.CanUndo;
        redo.Enabled = writable && document!.CanRedo;
        details.Text =
            selected == null ? "Select a translation to inspect and edit." : $"#{selected.Hash:X8} · Slot 0x{selected.SlotOffset:X} · Original value 0x{selected.ValueOffset:X} ({selected.ByteLength} bytes)";
    }

    private bool HasDraft => selected != null && document?.CanWrite == true && translation.Text != displayedTranslation;

    private void ApplyDraft()
    {
        if (!HasDraft)
            return;
        document!.SetValue(selected!.Hash, translation.Text);
        displayedTranslation = translation.Text;
        saved = false;
    }

    private bool MayClose() => (!HasDraft && (document?.Dirty != true || saved)) || MessageBox.Show(this,
        "Discard unstaged dictionary changes?", Text, MessageBoxButtons.YesNo) == DialogResult.Yes;
    private void Save()
    {
        if (document == null)
            return;
        ApplyDraft();
        if (stage != null)
        {
            stage(document.Export());
            saved = true;
            status.Text = "Validated dictionary staged.";
            return;
        }

        using var dialog = new SaveFileDialog
        {
            Filter = "Dictionary (*.dct)|*.dct",
            FileName = Path.GetFileNameWithoutExtension(source) + "_edited.dct",
            OverwritePrompt = false
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;
        document.SaveCopy(dialog.FileName);
        saved = true;
        status.Text = "Validated dictionary copy saved.";
    }

    private void Run(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
