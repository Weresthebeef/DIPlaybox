using DIPlaybox.Core;

namespace DIPlaybox;

/// <summary>
/// Browses DI2 Gateway properties recovered conservatively from decoded string
/// constants. Does not imply that displayName is literal text: often a
/// localization key. Choosing a record selects the underlying bytecode constant.
/// </summary>
public sealed class GatewayDi2BrowserForm : Form
{
    private readonly DataGridView list = new()
    {
        Dock = DockStyle.Fill,
        ReadOnly = true,
        AllowUserToAddRows = false,
        SelectionMode = DataGridViewSelectionMode.FullRowSelect,
        MultiSelect = false
    };
    private readonly TextBox search = new() { Width = 270, PlaceholderText = "Search name, display key, SKU, ID…" };
    private readonly CheckBox characters = new() { Text = "Characters only", AutoSize = true, Checked = true };
    private readonly Label status = new() { Dock = DockStyle.Bottom, Height = 26, Padding = new Padding(6) };
    private readonly IReadOnlyList<GatewayDi2Registry.Row> entries;

    public int? SelectedConstantOffset
    {
        get; private set;
    }

    public GatewayDi2BrowserForm(IReadOnlyList<GatewayDi2Registry.Row> entries)
    {
        this.entries = entries;
        Text = "DI Playbox — Disney Infinity 2.0 Gateway Records";
        Width = 1110;
        Height = 680;
        StartPosition = FormStartPosition.CenterParent;
        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 43, AutoScroll = true };
        var select = new Button { Text = "Edit selected displayName", AutoSize = true };
        select.Click += (_, _) => Choose();
        var localization = new Button { Text = "Find localization key", AutoSize = true };
        localization.Click += (_, _) =>
        {
            if (list.SelectedRows.Count != 1 ||
                list.SelectedRows[0].Tag is not GatewayDi2Registry.Row selected ||
                string.IsNullOrWhiteSpace(selected.DisplayName))
            {
                MessageBox.Show(this, "Select a character with a displayName key first.");
                return;
            }
            using var window = new LocalizationBrowserForm(selected.DisplayName);
            window.ShowDialog(this);
        };
        bar.Controls.Add(select);
        bar.Controls.Add(localization);
        bar.Controls.Add(search);
        bar.Controls.Add(characters);
        search.TextChanged += (_, _) => RefreshRows();
        characters.CheckedChanged += (_, _) => RefreshRows();
        list.Columns.Add("Group", "Lua PC");
        list.Columns.Add("Iv", "Record IV");
        list.Columns.Add("Id", "Figure ID");
        list.Columns.Add("Sku", "SKU");
        list.Columns.Add("Name", "Internal name");
        list.Columns.Add("Display", "displayName / localization key");
        list.Columns.Add("Type", "Type");
        list.Columns[0].Width = 65;
        list.Columns[1].Width = 85;
        list.Columns[2].Width = 110;
        list.Columns[3].Width = 70;
        list.Columns[4].Width = 220;
        list.Columns[5].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
        list.Columns[6].Width = 105;
        list.DoubleClick += (_, _) => Choose();
        Controls.Add(list);
        Controls.Add(status);
        Controls.Add(bar);
        RefreshRows();
    }

    private void RefreshRows()
    {
        list.Rows.Clear();
        foreach (var entry in entries)
        {
            if (characters.Checked && string.IsNullOrEmpty(entry.InternalName))
                continue;
            string searchText = string.Join(" ", entry.Id, entry.InternalName, entry.DisplayName,
                entry.Type, entry.RecordIv, entry.Properties.GetValueOrDefault("sku"));
            if (!searchText.Contains(search.Text, StringComparison.OrdinalIgnoreCase))
                continue;
            int i = list.Rows.Add(entry.Group, entry.RecordIv, entry.Id,
                entry.Properties.GetValueOrDefault("sku"), entry.InternalName, entry.DisplayName, entry.Type);
            list.Rows[i].Tag = entry;
        }
        status.Text = $"Showing {list.Rows.Count:N0} of {entries.Count:N0} opcode-reconstructed characters. "
            + "ID is the figure ID; sku is a separate field (shown in decoded properties). displayName is a localization key.";
    }

    private void Choose()
    {
        if (list.SelectedRows.Count != 1 ||
            list.SelectedRows[0].Tag is not GatewayDi2Registry.Row entry)
            return;
        if (entry.DisplayNameConstantOffset == null)
        {
            MessageBox.Show(this, "This record has no safely mapped displayName string constant.");
            return;
        }
        SelectedConstantOffset = entry.DisplayNameConstantOffset;
        DialogResult = DialogResult.OK;
        Close();
    }
}
