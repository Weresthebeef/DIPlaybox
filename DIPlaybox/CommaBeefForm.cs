using DIPlaybox.Core;
using Microsoft.VisualBasic;

namespace DIPlaybox;

internal sealed class CommaBeefForm : Form
{
    readonly DataGridView grid = new()
    {
        Dock = DockStyle.Fill,
        VirtualMode = true,
        AllowUserToAddRows = false,
        AllowUserToDeleteRows = false,
        AllowUserToResizeRows = false,
        BackgroundColor = Color.WhiteSmoke,
        RowHeadersWidth = 72,
        BorderStyle = BorderStyle.None,
        AutoGenerateColumns = false,
        ColumnHeadersHeight = 32,
        ClipboardCopyMode = DataGridViewClipboardCopyMode.EnableWithoutHeaderText,
        AlternatingRowsDefaultCellStyle = new()
        {
            BackColor = Color.FromArgb(242, 247, 253)
        }
    };
    readonly ToolStrip bar = new()
    {
        GripStyle = ToolStripGripStyle.Hidden
    };
    readonly FlowLayoutPanel options = new()
    {
        Dock = DockStyle.Top,
        AutoSize = true,
        Padding = new(5)
    };
    readonly TextBox filter = new()
    {
        Width = 250,
        PlaceholderText = "Filter rows  (Ctrl+F)"
    };
    readonly CheckBox header = new()
    {
        Checked = true,
        AutoSize = true,
        Text = "First row is header",
        Margin = new(8, 6, 5, 0)
    };
    readonly ComboBox field = new()
    {
        Width = 155,
        DropDownStyle = ComboBoxStyle.DropDownList
    };
    readonly ComboBox delimiter = new()
    {
        Width = 108,
        DropDownStyle = ComboBoxStyle.DropDownList
    };
    readonly ToolStripStatusLabel status = new()
    {
        Spring = true,
        TextAlign = ContentAlignment.MiddleLeft
    };
    readonly System.Windows.Forms.Timer delay = new()
    {
        Interval = 260
    };
    readonly List<string[][]> undo = [], redo = [];
    DelimitedTable table = DelimitedTable.Empty();
    string[][]? saved;
    string? file;
    string display = "Untitled.csv";
    int[] view = [];
    int sort = -1;
    bool desc, busy, reset;
    int query;
    static readonly char[] separators = [',', '\t', ';', '|'];
    static readonly string[] names = ["Comma", "Tab", "Semicolon", "Pipe"];
    const string Types = "Delimited files|*.csv;*.tsv;*.txt;*.psv|All files|*.*";
    internal static bool Supports(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".csv" or ".tsv" or ".psv";
    internal CommaBeefForm(string? initial = null, ArchiveService? archive = null, ArchiveItem? entry = null)
    {
        Width = 1120;
        Height = 720;
        MinimumSize = new Size(800, 420);
        StartPosition = FormStartPosition.CenterParent;
        void Button(string title, Action action, string tooltip = "")
        {
            var b = new ToolStripButton(title)
            {
                ToolTipText = tooltip.Length == 0 ? title : tooltip
            };
            b.Click += (_, _) => action();
            bar.Items.Add(b);
        }

        Button("New", NewTable);
        Button("Open…", Pick, "Open a file using the delimiter selected below (Ctrl+O)");
        Button("Save", () => Save(false, false), "Save all records in file order (Ctrl+S)");
        Button("Save As…", () => Save(true, false));
        Button("Export View…", () => Save(true, true), "Write only visible rows in display order");
        bar.Items.Add(new ToolStripSeparator());
        Button("Undo", () => History(undo, redo));
        Button("Redo", () => History(redo, undo));
        Button("Paste", Paste, "Paste tab-separated cells at the selected cell (Ctrl+V)");
        Button("Replace…", ReplaceVisible, "Replace in filtered rows and the selected filter column (Ctrl+H)");
        Button("+ Row", AddRow);
        Button("Delete Rows", DeleteRows);
        Button("+ Column", () => Column(1));
        Button("Rename", () => Column(0));
        Button("Delete Column", () => Column(-1));
        bar.Dock = DockStyle.Top;
        delimiter.Items.Add("Auto");
        delimiter.Items.AddRange(names);
        delimiter.SelectedIndex = 0;
        options.Controls.AddRange([
                filter,
                field,
                header,
                new Label { AutoSize = true, Text = "Open as", Margin = new(10, 7, 0, 0) },
                delimiter
            ]);
        var clear = new Button
        {
            AutoSize = true,
            Text = "Reset View"
        };
        clear.Click += (_, _) => ResetView();
        options.Controls.Add(clear);
        var bottom = new StatusStrip();
        bottom.Items.Add(status);
        Controls.Add(grid);
        Controls.Add(options);
        Controls.Add(bar);
        Controls.Add(bottom);
        grid.CellValueNeeded += (_, e) =>
        {
            if ((uint)e.RowIndex < view.Length && e.ColumnIndex >= 0)
                e.Value = DelimitedTable.At(table.Rows[view[e.RowIndex]], e.ColumnIndex);
        };
        grid.CellValuePushed += (_, e) =>
        {
            if ((uint)e.RowIndex >= view.Length)
                return;
            int i = view[e.RowIndex], j = e.ColumnIndex;
            string value = e.Value?.ToString() ?? "";
            if (DelimitedTable.At(table.Rows[i], j) == value)
                return;
            var rows = (string[][])table.Rows.Clone();
            var row = (string[])rows[i].Clone();
            if (row.Length <= j)
                row = [.. row, .. Enumerable.Repeat("", j + 1 - row.Length)];
            row[j] = value;
            rows[i] = row;
            Remember(rows);
            if (sort >= 0 || filter.Text.Length > 0)
                Queue();
        };
        grid.EditingControlShowing += (_, e) =>
        {
            if (e.Control is TextBox box)
                box.MaxLength = 0;
        };
        grid.RowPostPaint += (_, e) =>
        {
            if ((uint)e.RowIndex < view.Length)
                TextRenderer.DrawText(
                    e.Graphics,
                    (view[e.RowIndex] + 1).ToString(),
                    grid.Font,
                    new Rectangle(e.RowBounds.Left, e.RowBounds.Top, grid.RowHeadersWidth - 5, e.RowBounds.Height),
                    Color.DimGray,
                    TextFormatFlags.Right | TextFormatFlags.VerticalCenter
                );
        };
        grid.ColumnHeaderMouseClick += (_, e) =>
        {
            if (e.Button != MouseButtons.Left || !grid.EndEdit())
                return;
            desc = sort == e.ColumnIndex && !desc;
            sort = e.ColumnIndex;
            RefreshRows();
        };
        filter.TextChanged += (_, _) => Queue();
        field.SelectedIndexChanged += (_, _) => Queue();
        header.CheckedChanged += (_, _) =>
        {
            if (!reset)
                ResetView();
        };
        delay.Tick += (_, _) => RefreshRows();
        FormClosing += (_, e) =>
        {
            if (busy || !Discard())
                e.Cancel = true;
        };
        FormClosed += (_, _) =>
        {
            query++;
            delay.Dispose();
        };
        Shown += (_, _) =>
        {
            if (initial != null)
                LoadTable(initial, archive, entry);
        };
        saved = table.Rows;
        ResetView();
    }

    void State()
    {
        Text = $"{(saved != table.Rows ? "* " : "")}{display} — CommaBeef | DI Playbox";
        int total = Math.Max(0, table.Rows.Length - (header.Checked ? 1 : 0));
        status.Text =
            $"{view.Length:N0} of {total:N0} rows    ·    {grid.ColumnCount} columns    ·    {names[Array.IndexOf(separators, table.Separator)]}    ·    {table.Encoding.WebName}    ·    Save keeps file order. Export View follows the grid.";
    }

    bool Discard() => grid.EndEdit() && (table.Rows == saved || MessageBox.Show(
        this,
        "Discard unsaved changes to " + display + "?",
        "CommaBeef",
        MessageBoxButtons.YesNo,
        MessageBoxIcon.Warning,
        MessageBoxDefaultButton.Button2
    ) == DialogResult.Yes);
    void Queue()
    {
        if (reset || busy)
            return;
        query++;
        delay.Stop();
        delay.Start();
    }

    void ResetView()
    {
        reset = true;
        delay.Stop();
        query++;
        sort = -1;
        filter.Clear();
        view = [];
        grid.RowCount = 0;
        grid.Columns.Clear();
        field.Items.Clear();
        field.Items.Add("All columns");
        int width = table.Rows.Length == 0 ? 1 : table.Rows.Max(r => r.Length);
        for (int i = 0; i < width; i++)
        {
            string title = header.Checked && table.Rows.Length > 0 ? DelimitedTable.At(table.Rows[0], i) : "";
            if (title.Length == 0)
                title = $"Column {i + 1}";
            field.Items.Add($"{i + 1}. {title}");
            grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                HeaderText = title,
                Width = i == 0 ? 240 : 155,
                MaxInputLength = int.MaxValue,
                SortMode = DataGridViewColumnSortMode.Programmatic
            });
        }

        field.SelectedIndex = 0;
        reset = false;
        RefreshRows();
    }

    async void RefreshRows()
    {
        delay.Stop();
        int token = ++query, col = field.SelectedIndex - 1, key = sort;
        var source = table;
        string search = filter.Text;
        bool first = header.Checked, reverse = desc;
        status.Text = "Updating rows…";
        int[] result = search.Length == 0 && key < 0 ? source.View(first, search, col, key,
            reverse) : await Task.Run(() => source.View(first, search, col, key, reverse));
        if (token != query || IsDisposed)
            return;
        if (grid.IsCurrentCellInEditMode)
        {
            Queue();
            return;
        }

        grid.CurrentCell = null;
        view = result;
        grid.RowCount = result.Length;
        foreach (DataGridViewColumn column in grid.Columns)
            column.HeaderCell.SortGlyphDirection =
                column.Index != key ? SortOrder.None : reverse ? SortOrder.Descending : SortOrder.Ascending;
        grid.Invalidate();
        State();
    }

    void Remember(string[][] rows)
    {
        undo.Add(table.Rows);
        if (undo.Count > Math.Clamp(2_000_000 / Math.Max(1, rows.Length), 2, 40))
            undo.RemoveAt(0);
        redo.Clear();
        table = table with
        {
            Rows = rows
        };
        query++;
        State();
    }

    void History(List<string[][]> from, List<string[][]> to)
    {
        if (!grid.EndEdit() || from.Count == 0)
            return;
        to.Add(table.Rows);
        table = table with
        {
            Rows = from[^1]
        };
        from.RemoveAt(from.Count - 1);
        ResetView();
    }

    void NewTable()
    {
        if (!Discard())
            return;
        Install(DelimitedTable.Empty(), "Untitled.csv", null);
    }

    void Install(DelimitedTable data, string name, string? target)
    {
        table = data;
        file = target;
        display = name;
        saved = table.Rows;
        undo.Clear();
        redo.Clear();
        reset = true;
        header.Checked = true;
        reset = false;
        ResetView();
    }

    void Busy(bool value)
    {
        if (value)
            busy = true;
        bar.Enabled = options.Enabled = grid.Enabled = !value;
        UseWaitCursor = value;
        busy = value;
        if (value)
        {
            query++;
            delay.Stop();
        }
    }

    void Pick()
    {
        using var d = new OpenFileDialog
        {
            Filter = Types
        };
        if (d.ShowDialog(this) == DialogResult.OK && Discard())
            LoadTable(d.FileName);
    }

    async void LoadTable(string path, ArchiveService? archive = null, ArchiveItem? item = null)
    {
        char? sep = delimiter.SelectedIndex > 0 ? separators[delimiter.SelectedIndex - 1] : null;
        Busy(true);
        status.Text = "Opening " + path;
        try
        {
            var data = await Task.Run(() => DelimitedTable.Read(FileTools.Read(archive, item, path,
                DelimitedTable.MaxBytes), path, sep));
            Install(data, Path.GetFileName(path), item == null ? path : null);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "CommaBeef");
            RefreshRows();
        }
        finally
        {
            Busy(false);
        }
    }

    async void Save(bool ask, bool export)
    {
        if (!grid.EndEdit())
            return;
        string? target = file;
        char sep = table.Separator;
        if (ask || file == null)
        {
            using var d = new SaveFileDialog
            {
                Title = export ? "Export visible rows" : "Save all rows",
                Filter = "Comma CSV|*.csv|Tab TSV|*.tsv|Semicolon CSV|*.csv|Pipe PSV|*.psv",
                FilterIndex = Array.IndexOf(separators, sep) + 1,
                FileName = Path.GetFileNameWithoutExtension(display) + (export ? "-view" : "")
            };
            if (d.ShowDialog(this) != DialogResult.OK)
                return;
            target = d.FileName;
            sep = separators[d.FilterIndex - 1];
            if (export && file != null && string.Equals(Path.GetFullPath(file), target,
                StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show(this, "Export to a different file to keep the full table intact.", "CommaBeef");
                return;
            }
        }

        if (target == null)
            return;
        Busy(true);
        status.Text = "Writing " + target;
        bool first = header.Checked, reverse = desc;
        string search = filter.Text;
        int col = field.SelectedIndex - 1, key = sort;
        try
        {
            await Task.Run(() =>
            {
                IEnumerable<int> ids = Enumerable.Range(0, table.Rows.Length);
                if (export)
                {
                    ids = table.View(first, search, col, key, reverse);
                    if (first && table.Rows.Length > 0)
                        ids = ids.Prepend(0);
                }

                table.Write(target, ids, sep);
            });
            if (!export)
            {
                file = target;
                display = Path.GetFileName(target);
                saved = table.Rows;
                table = table with
                {
                    Separator = sep
                };
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "CommaBeef");
        }
        finally
        {
            Busy(false);
            RefreshRows();
        }
    }

    void Paste()
    {
        if (!grid.EndEdit() || grid.CurrentCell == null)
            return;
        try
        {
            string text = Clipboard.GetText();
            if (text.Length == 0)
                return;
            var block = text.IndexOfAny(['\n', '\r', '\t']) < 0 ? new string[][]
            {
                [text]
            }

            : DelimitedTable.Read(System.Text.Encoding.UTF8.GetBytes(text), "clipboard.tsv", '\t').Rows;
            int x = grid.CurrentCell.ColumnIndex, y = grid.CurrentCell.RowIndex;
            if (block.Length > view.Length - y || block.Any(r => r.Length > grid.ColumnCount - x))
            {
                MessageBox.Show(
                    this,
                    "The pasted range must fit in the visible rows and columns. Add rows or columns first.",
                    "CommaBeef"
                );
                return;
            }

            var rows = (string[][])table.Rows.Clone();
            for (int r = 0; r < block.Length; r++)
            {
                int index = view[y + r];
                var row = rows[index].ToList();
                while (row.Count < x + block[r].Length)
                    row.Add("");
                for (int c = 0; c < block[r].Length; c++)
                    row[x + c] = block[r][c];
                rows[index] = row.ToArray();
            }

            Remember(rows);
            RefreshRows();
        }
        catch (Exception e)
        {
            MessageBox.Show(this, e.Message, "CommaBeef");
        }
    }

    async void ReplaceVisible()
    {
        if (!grid.EndEdit())
            return;
        using var dialog = new Form
        {
            Text = "Replace in filtered rows",
            ClientSize = new Size(400, 163),
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            ShowInTaskbar = false,
            MaximizeBox = false,
            MinimizeBox = false
        };
        var find = new TextBox
        {
            Left = 15,
            Top = 15,
            Width = 370,
            PlaceholderText = "Find text",
            Text = filter.Text
        };
        var replacement = new TextBox
        {
            Left = 15,
            Top = 48,
            Width = 370,
            PlaceholderText = "Replace with (blank removes the text)"
        };
        var scope = new Label
        {
            Left = 15,
            Top = 83,
            Width = 370,
            Text = "Case-insensitive  ·  " + field.Text,
            AutoEllipsis = true
        };
        var ok = new Button
        {
            Left = 184,
            Top = 116,
            Width = 115,
            Height = 30,
            Text = "Replace All",
            DialogResult = DialogResult.OK
        };
        var cancel = new Button
        {
            Left = 305,
            Top = 116,
            Width = 80,
            Height = 30,
            Text = "Cancel",
            DialogResult = DialogResult.Cancel
        };
        dialog.Controls.AddRange([find, replacement, scope, ok, cancel]);
        dialog.AcceptButton = ok;
        dialog.CancelButton = cancel;
        if (dialog.ShowDialog(this) != DialogResult.OK || find.TextLength == 0)
            return;
        string match = find.Text, value = replacement.Text, search = filter.Text;
        int col = field.SelectedIndex - 1;
        bool first = header.Checked;
        Busy(true);
        status.Text = "Checking matching cells…";
        try
        {
            var result = await Task.Run(() =>
            {
                var rows = (string[][])table.Rows.Clone();
                int count = 0;
                long budget = 0;
                foreach (int i in table.View(first, search, col, -1, false))
                {
                    var row = rows[i];
                    for (int j = 0; j < row.Length; j++)
                    {
                        if (col >= 0 && j != col)
                            continue;
                        if (!row[j].Contains(match, StringComparison.OrdinalIgnoreCase))
                            continue;
                        if (value.Length > match.Length)
                        {
                            int pos = 0;
                            while ((pos = row[j].IndexOf(match, pos, StringComparison.OrdinalIgnoreCase)) >= 0)
                            {
                                budget += value.Length - match.Length;
                                if (budget > DelimitedTable.MaxBytes)
                                    throw new InvalidDataException("Replacement is too large.");
                                pos += match.Length;
                            }
                        }

                        if (row == rows[i])
                            rows[i] = (string[])row.Clone();
                        rows[i][j] = row[j].Replace(match, value, StringComparison.OrdinalIgnoreCase);
                        count++;
                    }
                }

                return (rows, count);
            });
            if (result.count == 0)
                MessageBox.Show(this, "No matching cells.", "CommaBeef");
            else if (MessageBox.Show(
                this,
                $"Replace text in {result.count:N0} matching cells?",
                "CommaBeef",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question
            ) == DialogResult.Yes)
                Remember(result.rows);
        }
        catch (Exception e)
        {
            MessageBox.Show(this, e.Message, "CommaBeef");
        }
        finally
        {
            Busy(false);
            RefreshRows();
        }
    }

    void AddRow()
    {
        if (!grid.EndEdit())
            return;
        if (table.Rows.Length >= 1_000_000)
        {
            MessageBox.Show(this, "Record limit reached.");
            return;
        }

        int n = grid.ColumnCount;
        var rows = table.Rows.ToList();
        if (header.Checked && rows.Count == 0)
            rows.Add(["Column 1"]);
        rows.Add(Enumerable.Repeat("", n).ToArray());
        Remember(rows.ToArray());
        ResetView();
        grid.CurrentCell = grid[0, view.Length - 1];
        grid.BeginEdit(true);
    }

    void DeleteRows()
    {
        if (!grid.EndEdit())
            return;
        var ids = grid.SelectedCells.Cast<DataGridViewCell>().Select(x => view[x.RowIndex]).ToHashSet();
        if (ids.Count == 0 || MessageBox.Show(
            this,
            $"Delete {ids.Count:N0} selected rows?",
            "CommaBeef",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Warning
        ) != DialogResult.Yes)
            return;
        Remember(table.Rows.Where((_, i) => !ids.Contains(i)).ToArray());
        ResetView();
    }

    void Column(int mode)
    {
        if (!grid.EndEdit())
            return;
        int col = grid.CurrentCell?.ColumnIndex ?? Math.Max(0, field.SelectedIndex - 1);
        int width = grid.ColumnCount;
        if (mode > 0 && (width >= DelimitedTable.MaxColumns || (long)(width + 1) * table.Rows.Length > 5_000_000))
        {
            MessageBox.Show(this, "Column or cell limit reached.");
            return;
        }

        if (mode < 0 && (width == 1 || MessageBox.Show(
            this,
            $"Delete column {col + 1} from all records?",
            "CommaBeef",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Warning
        ) != DialogResult.Yes))
            return;
        if (!header.Checked && mode == 0)
        {
            MessageBox.Show(this, "Enable the header row to rename columns.");
            return;
        }

        string name = "";
        if (header.Checked && mode >= 0)
        {
            name = Interaction.InputBox("Column name", "CommaBeef",
                mode == 0 ? grid.Columns[col].HeaderText : $"Column {width + 1}");
            if (name.Length == 0)
                return;
        }

        var input = table.Rows.Length == 0 ? new string[][]
        {
            [""]
        }

        : table.Rows;
        var rows = input.Select((r, i) =>
        {
            if (mode < 0)
                return r.Length <= col ? r : r.Where((_, j) => j != col).ToArray();
            if (mode == 0 && i != 0)
                return r;
            int pos = mode > 0 ? width : col;
            var next = r.ToList();
            while (next.Count <= pos)
                next.Add("");
            next[pos] = i == 0 ? name : "";
            return next.ToArray();
        }).ToArray();
        Remember(rows);
        ResetView();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keys)
    {
        if (busy)
            return base.ProcessCmdKey(ref msg, keys);
        switch (keys)
        {
            case Keys.Control | Keys.O:
                Pick();
                return true;
            case Keys.Control | Keys.S:
                Save(false, false);
                return true;
            case Keys.Control | Keys.Shift | Keys.S:
                Save(true, false);
                return true;
            case Keys.Control | Keys.F:
                filter.Focus();
                filter.SelectAll();
                return true;
            case Keys.Control | Keys.N:
                NewTable();
                return true;
        }

        if (keys == (Keys.Control | Keys.H))
        {
            ReplaceVisible();
            return true;
        }

        if (grid.Focused && !grid.IsCurrentCellInEditMode)
        {
            if (keys == (Keys.Control | Keys.V))
            {
                Paste();
                return true;
            }

            if (keys == (Keys.Control | Keys.Z))
            {
                History(undo, redo);
                return true;
            }

            if (keys == (Keys.Control | Keys.Y))
            {
                History(redo, undo);
                return true;
            }
        }

        return base.ProcessCmdKey(ref msg, keys);
    }
}
