using System.IO.Compression;
using DIPlaybox.Core;

namespace DIPlaybox;

public sealed class MainForm : Form
{
    private readonly ListView listing = new() { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = true, GridLines = true };
    private readonly TextBox filter = new() { Width = 200, PlaceholderText = "Filter filenames..." };
    private readonly ToolStripStatusLabel status = new("Open a ZIP or Disney Infinity archive.");
    private ArchiveService? archive;
    private readonly FileTools fileTools;

    private readonly FlowLayoutPanel bar;
    private readonly ToolStripProgressBar progress = new() { Visible = false };
    private readonly ToolStripButton cancel = new("Cancel") { Visible = false };
    private CancellationTokenSource? loading;
    private ArchiveItem[] folderOrder = Array.Empty<ArchiveItem>();
    private ArchiveItem[] displayOrder = Array.Empty<ArchiveItem>();
    private int sortColumn;
    private bool descending;
    private int sortRequest;
    private readonly string[] headings = { "Name", "File Type", "Size", "Packed", "Compression" };
    private IReadOnlyList<ArchiveItem> visible = Array.Empty<ArchiveItem>();

    public MainForm(string? startup)
    {
        Text = "DIPlaybox — Archive Manager";
        fileTools = new FileTools(this, message => status.Text = message, Error);
        Width = 1060;
        Height = 680;
        StartPosition = FormStartPosition.CenterScreen;
        AllowDrop = true;
        DragEnter += (_, e) => { if (e.Data?.GetDataPresent(DataFormats.FileDrop) == true) e.Effect = DragDropEffects.Copy; };
        DragDrop += (_, e) => { if (e.Data?.GetData(DataFormats.FileDrop) is string[] paths && paths.Length > 0) Open(paths[0]); };
        bar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 44, Padding = new Padding(5), AutoSize = true, WrapContents = true };
        AddButton(bar, "Open Archive", (_, _) => PickOpen());
        AddButton(bar, "New ZIP", (_, _) => NewZip());
        AddButton(bar, "Add Files", (_, _) => AddFiles());
        AddButton(bar, "Extract Selected", (_, _) => Extract(true));
        AddButton(bar, "Extract All", (_, _) => Extract(false));
        AddButton(bar, "Delete Selected", (_, _) => DeleteSelected());
        AddButton(bar, "Test Archive", (_, _) => TestArchive());
        AddButton(bar, "Files Toolbox", (_, _) => OpenToolbox());
        AddButton(bar, "Native Archive Editor", (_, _) =>
        {
            using var editor = new NativeArchiveEditorForm(archive?.PathName);
            editor.ShowDialog(this);
        });
        AddButton(bar, "About", (_, _) =>
        {
            using var about = new AboutForm();
            about.ShowDialog(this);
        });
        var filters = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(5, 0, 5, 5) };
        filters.Controls.Add(new Label { Text = "Filter:", AutoSize = true, Anchor = AnchorStyles.Left });
        filter.Width = 320;
        filters.Controls.Add(filter);
        filter.TextChanged += (_, _) => RefreshList();
        listing.Columns.Add(headings[0], 530);
        listing.Columns.Add(headings[1], 105);
        listing.Columns.Add(headings[2], 120, HorizontalAlignment.Right);
        listing.Columns.Add(headings[3], 120, HorizontalAlignment.Right);
        listing.Columns.Add(headings[4], 135);
        UpdateHeadings();
        listing.ColumnClick += async (_, e) => await SortListing(e.Column);
        listing.DoubleClick += async (_, _) =>
        {
            var item = SingleSelection();
            if (archive != null && item != null && CommaBeefForm.Supports(item.Name))
            {
                using var editor = new CommaBeefForm(item.Name, archive, item);
                editor.ShowDialog(this);
                return;
            }
            if (archive == null || item == null || !await fileTools.OpenMember(archive, item))
                Extract(true);
        };
        var bottom = new StatusStrip();
        bottom.Items.AddRange(new ToolStripItem[] { cancel, progress, status });
        cancel.Click += (_, _) =>
        {
            loading?.Cancel();
            cancel.Enabled = false;
            status.Text = "Cancelling…";
        };
        listing.VirtualMode = true;
        listing.RetrieveVirtualItem += (_, e) =>
        {
            var item = visible[e.ItemIndex];
            e.Item = new ListViewItem(new[] { item.Name, FileType(item.Name), item.Size.ToString("N0"),
                item.PackedSize.ToString("N0"), item.Method })
            {
                Tag = item
            };
        };
        Controls.Add(listing);
        Controls.Add(filters);
        Controls.Add(bar);
        Controls.Add(bottom);
        if (!string.IsNullOrWhiteSpace(startup))
            Shown += (_, _) => Open(startup);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            loading?.Cancel();
            archive?.Dispose();
            archive = null;
        }
        base.Dispose(disposing);
    }

    private static void AddButton(FlowLayoutPanel p, string title, EventHandler click)
    {
        var b = new Button { Text = title, AutoSize = true, Height = 29, Margin = new Padding(2) };
        b.Click += click;
        p.Controls.Add(b);
    }
    private void OpenToolbox()
    {
        using var toolbox = new FilesToolboxForm(archive, SingleSelection(), message => status.Text = message);
        toolbox.ShowDialog(this);
    }

    private ArchiveItem? SingleSelection() => listing.SelectedIndices.Count == 1
        ? visible[listing.SelectedIndices[0]] : null;

    private void PickOpen()
    {
        using var dialog = new OpenFileDialog { Filter = "ZIP / Disney Infinity archives (*.zip)|*.zip|All files (*.*)|*.*" };
        if (dialog.ShowDialog(this) == DialogResult.OK)
            Open(dialog.FileName);
    }

    private async void Open(string path)
    {
        if (loading != null || fileTools.OpenLoose(path))
            return;
        using var source = new CancellationTokenSource();
        loading = source;
        AllowDrop = bar.Enabled = listing.Enabled = filter.Enabled = false;
        cancel.Enabled = cancel.Visible = progress.Visible = true;
        progress.Value = 0;
        progress.Style = ProgressBarStyle.Marquee;
        status.Text = $"Opening {Path.GetFileName(path)}…";
        var updates = new Progress<(int done, int total)>(value =>
        {
            if (IsDisposed || loading != source || source.IsCancellationRequested)
                return;
            progress.Style = ProgressBarStyle.Blocks;
            progress.Maximum = Math.Max(1, value.total);
            progress.Value = value.done;
            status.Text = $"Reading {value.done:N0} / {value.total:N0} entries";
        });
        ArchiveService? next = null;
        try
        {
            next = await Task.Run(() =>
            {
                var clock = System.Diagnostics.Stopwatch.StartNew();
                return new ArchiveService(path, source.Token, (done, total) =>
                {
                    if (done != 0 && done != total && clock.ElapsedMilliseconds < 100)
                        return;
                    clock.Restart();
                    ((IProgress<(int, int)>)updates).Report((done, total));
                });
            }, source.Token);
            source.Token.ThrowIfCancellationRequested();
            var opened = next;
            var sorted = await Task.Run(() => opened.Items
                .OrderBy(item => FolderKey(item.Name), StringComparer.OrdinalIgnoreCase)
                .ThenBy(item => Path.GetFileName(item.Name), StringComparer.OrdinalIgnoreCase)
                .ThenBy(item => item.Name, StringComparer.Ordinal)
                .ToArray(), source.Token);
            source.Token.ThrowIfCancellationRequested();
            archive?.Dispose();
            sortRequest++;
            folderOrder = displayOrder = sorted;
            sortColumn = 0;
            descending = false;
            UpdateHeadings();
            archive = next;
            next = null;
            if (filter.TextLength == 0)
                RefreshList();
            else
                filter.Clear();
            Text = $"DIPlaybox — Archive Manager — {Path.GetFileName(path)}";
            string profile = archive.Kind == ArchiveKind.DisneyInfinity ? $" ({archive.EncryptionProfile})" : "";
            status.Text = $"{archive.Kind}{profile} | {archive.Items.Count:N0} entries | {path}";
        }
        catch (OperationCanceledException) when (source.IsCancellationRequested)
        {
            if (!IsDisposed)
                status.Text = "Opening cancelled.";
        }
        catch (Exception ex) { if (!IsDisposed) Error(ex); }
        finally
        {
            next?.Dispose();
            loading = null;
            if (!IsDisposed)
            {
                if (archive == null)
                    RefreshList();
                cancel.Visible = progress.Visible = false;
                AllowDrop = bar.Enabled = listing.Enabled = filter.Enabled = true;
            }
        }
    }

    // Sort parent files before descendants. A low separator keeps "a/sub"
    // beside "a" even when sibling folders such as "a-2" exist.
    private static string FolderKey(string path)
    {
        int slash = path.LastIndexOf('/');
        return slash < 0 ? string.Empty : path[..slash].Replace('/', '\0');
    }

    private static string FileType(string name)
    {
        if (name.EndsWith('/') || name.EndsWith('\\'))
            return "Folder";
        string ext = Path.GetExtension(name);
        return ext.Length <= 1 || ext.Length == Path.GetFileName(name).Length
            ? "No extension" : ext[1..].ToUpperInvariant();
    }

    private void UpdateHeadings()
    {
        for (int i = 0; i < headings.Length; i++)
            listing.Columns[i].Text = headings[i] + (sortColumn != i ? "" : descending ? " ▼" : " ▲");
    }

    // Stable sorts retain the existing folder hierarchy within equal keys.
    private static ArchiveItem[] OrderEntries(ArchiveItem[] source, int column, bool reverse)
    {
        ArchiveItem[] By<T>(Func<ArchiveItem, T> key, IComparer<T>? comparer = null) =>
            (reverse ? source.OrderByDescending(key, comparer) : source.OrderBy(key, comparer)).ToArray();
        return column switch
        {
            0 => reverse ? source.Reverse().ToArray() : source,
            1 => By(x => FileType(x.Name), StringComparer.OrdinalIgnoreCase),
            2 => By(x => x.Size),
            3 => By(x => x.PackedSize),
            4 => By(x => x.Method, StringComparer.OrdinalIgnoreCase),
            _ => throw new ArgumentOutOfRangeException(nameof(column))
        };
    }

    private async Task SortListing(int column)
    {
        if (archive == null || loading != null)
            return;
        int request = ++sortRequest;
        descending = column == sortColumn && !descending;
        sortColumn = column;
        UpdateHeadings();
        var source = folderOrder;
        bool reverse = descending;
        var sorted = await Task.Run(() => OrderEntries(source, column, reverse));
        if (IsDisposed || request != sortRequest || source != folderOrder || archive == null)
            return;

        // Virtual list indices change meaning after sorting, even for duplicate paths.
        var selected = new HashSet<ArchiveItem>(Selected(), ReferenceEqualityComparer.Instance);
        var focused = listing.FocusedItem?.Tag as ArchiveItem;
        listing.BeginUpdate();
        try
        {
            displayOrder = sorted;
            RefreshList();
            int first = -1;
            for (int i = 0; i < visible.Count && (selected.Count > 0 || focused != null); i++)
            {
                if (selected.Remove(visible[i]))
                {
                    listing.SelectedIndices.Add(i);
                    if (first < 0)
                        first = i;
                }
                if (ReferenceEquals(visible[i], focused))
                {
                    listing.Items[i].Focused = true;
                    focused = null;
                }
            }
            if (visible.Count > 0)
                listing.EnsureVisible(Math.Max(0, first));
        }
        finally { listing.EndUpdate(); }
    }

    private void RefreshList()
    {
        listing.SelectedIndices.Clear();
        if (archive == null)
            folderOrder = displayOrder = Array.Empty<ArchiveItem>();
        var items = displayOrder;
        string query = filter.Text;
        visible = query.Length == 0 ? items :
            items.Where(item => item.Name.Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray();
        listing.VirtualListSize = visible.Count;
        listing.Invalidate();
    }

    private List<ArchiveItem> Selected() =>
        listing.SelectedIndices.Cast<int>().Select(index => visible[index]).ToList();

    private void Extract(bool selectedOnly)
    {
        if (archive == null)
            return;
        var items = selectedOnly ? Selected() : archive.Items.ToList();
        if (items.Count == 0)
        {
            MessageBox.Show(this, "No entries selected.");
            return;
        }
        using var d = new FolderBrowserDialog { Description = "Choose extraction destination" };
        if (d.ShowDialog(this) != DialogResult.OK)
            return;
        try
        {
            UseWaitCursor = true;
            archive.Extract(items, d.SelectedPath);
            status.Text = $"Extracted {items.Count:N0} entries to {d.SelectedPath}";
            MessageBox.Show(this, "Extraction complete.", "DI Playbox");
        }
        catch (Exception ex) { Error(ex); }
        finally { UseWaitCursor = false; }
    }
    private void TestArchive()
    {
        if (archive == null)
            return;
        try
        {
            UseWaitCursor = true;
            foreach (var item in archive.Items.Where(x => !x.Name.EndsWith('/')))
                archive.Read(item);
            MessageBox.Show(this, $"Read and validated {archive.Items.Count} entries.", "Archive test");
        }
        catch (Exception ex) { Error(ex); }
        finally { UseWaitCursor = false; }
    }
    private void NewZip()
    {
        using var d = new SaveFileDialog { Filter = "ZIP archive (*.zip)|*.zip", DefaultExt = "zip" };
        if (d.ShowDialog(this) != DialogResult.OK)
            return;
        try
        {
            using (var z = ZipFile.Open(d.FileName, ZipArchiveMode.Create))
            {
            }
            Open(d.FileName);
        }
        catch (Exception ex) { Error(ex); }
    }
    private void AddFiles()
    {
        if (!RequireWritableZip())
            return;
        using var d = new OpenFileDialog { Multiselect = true, Title = "Add files to ZIP" };
        if (d.ShowDialog(this) != DialogResult.OK)
            return;
        string path = archive!.PathName;
        archive.Dispose();
        archive = null;
        try
        {
            using (var z = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                foreach (var file in d.FileNames)
                {
                    string name = Path.GetFileName(file);
                    z.GetEntry(name)?.Delete();
                    z.CreateEntryFromFile(file, name, CompressionLevel.Optimal);
                }
            }
        }
        catch (Exception ex) { Error(ex); }
        finally { Open(path); }
    }
    private void DeleteSelected()
    {
        if (!RequireWritableZip())
            return;
        var selected = Selected();
        if (selected.Count == 0)
            return;
        if (MessageBox.Show(this, $"Delete {selected.Count} entries?", "Confirm", MessageBoxButtons.YesNo) != DialogResult.Yes)
            return;
        string path = archive!.PathName;
        archive.Dispose();
        archive = null;
        try
        {
            using (var z = ZipFile.Open(path, ZipArchiveMode.Update))
                foreach (var item in selected)
                    z.GetEntry(item.Name)?.Delete();
        }
        catch (Exception ex) { Error(ex); }
        finally { Open(path); }
    }
    private bool RequireWritableZip()
    {
        if (archive == null)
        {
            MessageBox.Show(this, "Open or create an archive first.");
            return false;
        }
        if (archive.Kind == ArchiveKind.StandardZip)
            return true;
        MessageBox.Show(this, "Disney Infinity archives are read-only to avoid corrupting game assets. Extract or create a standard ZIP instead.");
        return false;
    }
    private void Error(Exception ex)
    {
        status.Text = ex.Message;
        MessageBox.Show(this, ex.Message, "DI Playbox error", MessageBoxButtons.OK, MessageBoxIcon.Error);
    }
}
