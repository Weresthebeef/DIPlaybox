using DIPlaybox.Core;
using System.Text;

namespace DIPlaybox;

/// <summary>Read-only search of localization keys in game files and archives.</summary>
public sealed class LocalizationBrowserForm : Form
{
    private readonly TextBox folder = new() { Width = 600 };
    private readonly TextBox keys = new() { Width = 210, PlaceholderText = "e.g. IGP_CaptainAmerica" };
    private readonly Button scan = new() { Text = "Search", AutoSize = true };
    private readonly Button cancel = new() { Text = "Cancel", AutoSize = true, Enabled = false };
    private readonly DataGridView grid = new()
    {
        Dock = DockStyle.Fill,
        ReadOnly = true,
        AllowUserToAddRows = false,
        SelectionMode = DataGridViewSelectionMode.FullRowSelect,
        MultiSelect = false
    };
    private readonly TextBox info = new() { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both };
    private readonly Label status = new() { Dock = DockStyle.Bottom, Height = 28 };
    private readonly List<LocalizationDiscovery.Match> matches = new();
    private CancellationTokenSource? token;

    public LocalizationBrowserForm(string? initialKey = null, string? initialFolder = null)
    {
        Text = "DI Playbox — Localization Browser (discovery only)";
        Width = 1220;
        Height = 770;
        StartPosition = FormStartPosition.CenterParent;
        folder.Text = initialFolder ?? "";
        keys.Text = initialKey ?? "";
        var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 76, AutoScroll = true };
        var row1 = new FlowLayoutPanel { Width = 1190, Height = 35, WrapContents = false };
        row1.Controls.Add(new Label { Text = "Game / assets folder:", AutoSize = true });
        row1.Controls.Add(folder);
        var browse = new Button { Text = "Browse...", AutoSize = true };
        browse.Click += (_, _) =>
        {
            using var choose = new FolderBrowserDialog { Description = "Select Disney Infinity game or assets folder" };
            if (choose.ShowDialog(this) == DialogResult.OK)
                folder.Text = choose.SelectedPath;
        };
        row1.Controls.Add(browse);
        var row2 = new FlowLayoutPanel { Width = 1190, Height = 35, WrapContents = false };
        row2.Controls.Add(new Label { Text = "Localization key(s):", AutoSize = true });
        row2.Controls.Add(keys);
        scan.Click += async (_, _) => await SearchAsync();
        cancel.Click += (_, _) => token?.Cancel();
        row2.Controls.Add(scan);
        row2.Controls.Add(cancel);
        var export = new Button { Text = "Export CSV", AutoSize = true };
        export.Click += (_, _) => Export();
        row2.Controls.Add(export);
        top.Controls.Add(row1);
        top.Controls.Add(row2);

        foreach (var (name, width) in new[] {
            ("Key",180), ("File",310), ("ZIP member",210),
            ("Encoding",100), ("Byte offset",105), ("Context",300)
        })
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = name, Width = width });
        grid.Columns[5].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
        grid.SelectionChanged += (_, _) =>
        {
            if (grid.SelectedRows.Count != 1 ||
                grid.SelectedRows[0].Tag is not LocalizationDiscovery.Match m)
                return;
            info.Text = $"Key: {m.Key}\r\nFile: {m.File}\r\nMember: {m.ArchiveMember ?? "(loose)"}\r\n" +
                $"Encoding: {m.Encoding}\r\nOffset: 0x{m.ByteOffset:X}\r\n\r\nNearby content:\r\n{m.Context}\r\n\r\n" +
                "This occurrence may be only a reference; it is not a confirmed localization definition.";
        };
        var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, SplitterDistance = 430 };
        split.Panel1.Controls.Add(grid);
        split.Panel2.Controls.Add(info);
        Controls.Add(split);
        Controls.Add(status);
        Controls.Add(top);
        status.Text = "Read-only search. No localization format is assumed; no game files will be modified.";
        FormClosing += (_, _) => token?.Cancel();
    }

    private async Task SearchAsync()
    {
        if (token != null)
            return;
        if (!Directory.Exists(folder.Text))
        {
            MessageBox.Show(this, "Select a valid game folder.");
            return;
        }
        string[] search = keys.Text.Split(new[] { ',', ';', '\r', '\n' },
            StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (search.Length == 0)
        {
            MessageBox.Show(this, "Enter a localization key.");
            return;
        }
        using var current = new CancellationTokenSource();
        token = current;
        scan.Enabled = false;
        cancel.Enabled = true;
        matches.Clear();
        grid.Rows.Clear();
        try
        {
            IProgress<string> progress = new Progress<string>(message => status.Text = message);
            var report = await LocalizationDiscovery.ScanAsync(folder.Text, search, progress, current.Token);
            matches.AddRange(report.Matches);
            foreach (var m in matches)
            {
                int i = grid.Rows.Add(m.Key, m.File, m.ArchiveMember ?? "",
                    m.Encoding, $"0x{m.ByteOffset:X}", m.Context);
                grid.Rows[i].Tag = m;
            }
            status.Text = $"{matches.Count:N0} matches, {report.FilesExamined:N0} files, " +
                $"{report.ArchivesExamined:N0} archives, {report.FilesSkipped:N0} skipped.";
            info.Text = report.Warnings.Count == 0
                ? "Select a hit. Matches may be references rather than localization definitions."
                : "Warnings:\r\n" + string.Join("\r\n", report.Warnings);
        }
        catch (OperationCanceledException) { status.Text = "Search cancelled; original files unchanged."; }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Localization search"); }
        finally { token = null; scan.Enabled = true; cancel.Enabled = false; }
    }

    private void Export()
    {
        if (matches.Count == 0)
            return;
        using var dialog = new SaveFileDialog { Filter = "CSV (*.csv)|*.csv", FileName = "localization-search.csv" };
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;
        static string Q(string s) => "\"" + s.Replace("\"", "\"\"") + "\"";
        try
        {
            using var writer = new StreamWriter(dialog.FileName, false, new UTF8Encoding(true));
            writer.WriteLine("Key,File,Member,Encoding,Offset,Context");
            foreach (var m in matches)
                writer.WriteLine(string.Join(",", new[] {
                    m.Key, m.File, m.ArchiveMember ?? "", m.Encoding,
                    m.ByteOffset.ToString(), m.Context
                }.Select(Q)));
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "CSV export"); }
    }
}
