using System.Text.RegularExpressions;
using DIPlaybox.Core;

namespace DIPlaybox;
/// <summary>Edits uniquely named native DNA string fields using the existing static compiler.</summary>
internal sealed class CharacterDnaEditorForm : Form
{
    private static readonly string[] EditableFields = ["Name", "ActorTypeMask", "Hierarchy", "DialogID", "LoadAudio",
        "iconName", "ToolSet", "FileName"];
    private readonly byte[] original;
    private readonly string name;
    private readonly Action<byte[]>? stage;
    private readonly Dictionary<string, string> baseline;
    private readonly DataGridView grid = new()
    {
        Dock = DockStyle.Fill,
        AllowUserToAddRows = false,
        AllowUserToDeleteRows = false,
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
        RowHeadersVisible = false
    };
    private readonly ToolStripStatusLabel status = new();
    private bool saved;
    public CharacterDnaEditorForm(string name, byte[] bytes, Action<byte[]>? stage)
    {
        this.name = name;
        original = bytes;
        this.stage = stage;
        Text = "DIPlaybox — Character DNA — " + Path.GetFileName(name);
        Size = new Size(870, 540);
        MinimumSize = new Size(620, 420);
        StartPosition = FormStartPosition.CenterParent;
        var document = LuaDecoder.Analyze(bytes);
        baseline = ReadFields(document.Source);
        bool writable = document.IsBytecode && baseline.Count != 0;
        if (writable)
        {
            try
            {
                NativeDnaEditor.Edit(bytes, baseline);
            }
            catch (Exception ex) when (ex is InvalidDataException or NotSupportedException or ArgumentException or OverflowException)
            {
                writable = false;
                status.Text = ex.Message;
            }
        }

        var heading = new Label
        {
            Dock = DockStyle.Top,
            Height = 50,
            Padding = new Padding(8),
            Text = "Native DNA identity and routing strings. Only unique literal string fields can be edited. View the full script via Lua Viewer."
        };
        grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "Field",
            HeaderText = "DNA field",
            ReadOnly = true,
            FillWeight = 32
        });
        grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "Value",
            HeaderText = "Value",
            ReadOnly = !writable,
            FillWeight = 68
        });
        foreach (var field in baseline)
            grid.Rows.Add(field.Key, field.Value);
        var bar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            Padding = new Padding(5)
        };
        var view = new Button
        {
            Text = "View full Lua / DNA",
            AutoSize = true
        };
        var reset = new Button
        {
            Text = "Reset values",
            AutoSize = true,
            Enabled = writable
        };
        var save = new Button
        {
            Text = stage == null ? "Save DNA copy" : "Stage archive replacement",
            AutoSize = true,
            Enabled = writable
        };
        bar.Controls.AddRange([view, reset, save]);
        var bottom = new StatusStrip();
        bottom.Items.Add(status);
        Controls.Add(grid);
        Controls.Add(bar);
        Controls.Add(heading);
        Controls.Add(bottom);
        if (string.IsNullOrEmpty(status.Text))
            status.Text =
                writable ? "Validated literal PC DNA. Source bytes preserved when unchanged." : "Inspection only: unsupported or ambiguous literal DNA.";
        view.Click += (_, _) =>
        {
            using var form = new LuaViewerForm(name, original);
            form.ShowDialog(this);
        };
        reset.Click += (_, _) =>
        {
            foreach (DataGridViewRow row in grid.Rows)
                row.Cells[1].Value = baseline[(string)row.Cells[0].Value];
        };
        grid.CellValueChanged += (_, _) => saved = false;
        save.Click += (_, _) => Save();
        FormClosing += (_, e) =>
        {
            grid.EndEdit();
            if (!saved && Changes().Count != 0 && MessageBox.Show(this, "Discard unstaged DNA changes?", Text,
                MessageBoxButtons.YesNo) != DialogResult.Yes)
                e.Cancel = true;
        };
    }

    internal static Dictionary<string, string> ReadFields(string source)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string field in EditableFields)
        {
            var matches = Regex.Matches(source, "(?<![A-Za-z0-9_])" + field + "\\s*=\\s*\"([^\"\\\\]*)\"");
            if (matches.Count == 1)
                result.Add(field, matches[0].Groups[1].Value);
        }

        return result;
    }

    private Dictionary<string, string> Changes() => grid.Rows.Cast<DataGridViewRow>().Where(r =>
        (string?)r.Cells[1].Value != baseline[(string)r.Cells[0].Value]).ToDictionary(r => (string)r.Cells[0].Value,
        r => (string?)r.Cells[1].Value ?? "");
    private void Save()
    {
        try
        {
            if (!grid.EndEdit())
                return;
            var changes = Changes();
            if (changes.Values.Any(v => v.Contains('\0')))
                throw new InvalidDataException("DNA strings cannot contain NUL.");
            byte[] bytes = NativeDnaEditor.Edit(original, changes);
            if (stage != null)
                stage(bytes);
            else
            {
                using var dialog = new SaveFileDialog
                {
                    Filter = "Native DNA (*.dnax)|*.dnax",
                    FileName = Path.GetFileNameWithoutExtension(name) + "_edited.dnax",
                    OverwritePrompt = false
                };
                if (dialog.ShowDialog(this) != DialogResult.OK)
                    return;
                using var stream = new FileStream(dialog.FileName, FileMode.CreateNew, FileAccess.Write);
                stream.Write(bytes);
            }

            saved = true;
            status.Text = "Validated DNA copy prepared.";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
