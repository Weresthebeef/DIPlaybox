using DIPlaybox.Core;

namespace DIPlaybox;

internal sealed class FilesToolboxForm : Form
{
    public FilesToolboxForm(ArchiveService? archive, ArchiveItem? selected, Action<string> reportStatus)
    {
        Text = "DIPlaybox — Files Toolbox";
        ClientSize = new Size(1080, 610);
        MinimumSize = new Size(390, 350);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;

        var status = new ToolStripStatusLabel();
        var statusBar = new StatusStrip();
        statusBar.Items.Add(status);
        var tools = new FileTools(this, message => { status.Text = message; reportStatus(message); },
            error => MessageBox.Show(this, error.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error));

        var sections = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 3,
            GrowStyle = TableLayoutPanelGrowStyle.AddRows,
            Padding = new Padding(10)
        };
        for (int column = 0; column < sections.ColumnCount; column++)
            sections.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 346));
        sections.Dock = DockStyle.None;
        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        scroll.Controls.Add(sections);
        AddSection(sections, "Native Formats",
            ("Native Format Inspector", () => { using var form = new NativeFormatInspectorForm(); form.ShowDialog(this); }
        ));
        if (archive != null && selected != null)
            AddSection(sections, "Selected Archive Entry", ("Inspect Selected Format", async () =>
            {
                Enabled = false;
                UseWaitCursor = true;
                byte[]? bytes = null;
                try
                {
                    bytes = await Task.Run(() => FileTools.Read(archive, selected, selected.Name, OctDocument.MaxBytes));
                }
                catch (Exception ex) { if (!IsDisposed) MessageBox.Show(this, ex.Message, Text); }
                finally { if (!IsDisposed) { Enabled = true; UseWaitCursor = false; } }
                if (bytes == null || IsDisposed)
                    return;
                using var form = new NativeFormatInspectorForm();
                form.ShowProbe(selected.Name, bytes, bytes.Length);
                form.ShowDialog(this);
            }
            ));
        AddSection(sections, "Character Tools",
            ("Character Mod Builder", () => { using var form = new CharacterBuilderForm(); form.ShowDialog(this); }
        ));
        AddSection(sections, "Lua & Gateway Tools",
            ("Lua Viewer (Open Lua)", () => tools.PickViewer(ViewerKind.Lua)),
            ("Gateway Editor", () => { using var form = new GatewayEditorForm(); form.ShowDialog(this); }
        ),
            ("Localization Browser", () => { using var form = new LocalizationBrowserForm(); form.ShowDialog(this); }
        ),
            ("DCT Dictionary Editor", () => tools.OpenDictionaryEditor()));
        AddSection(sections, "Data Tables", ("CommaBeef (CSV / TSV)", () => { using var editor = new CommaBeefForm(); editor.ShowDialog(this); }
        ));
        if (archive != null && selected != null && CommaBeefForm.Supports(selected.Name))
            AddSection(sections, "Selected Archive Entry", ("Edit in CommaBeef", () =>
            {
                using var editor = new CommaBeefForm(selected.Name, archive, selected);
                editor.ShowDialog(this);
            }
            ));
        AddSection(sections, "Audio",
            ("Audio Converter", () => { using var form = new AudioConverterForm(); form.ShowDialog(this); }
        ),
            ("FSB5 Sound Bank Editor", () => { using var form = new FsbEditorForm(); form.ShowDialog(this); }
        ));
        AddSection(sections, "Asset Viewers",
            ("BENT / MTB Viewer", () => tools.PickViewer(ViewerKind.Resource)),
            ("Texture / Model Viewer", () => tools.PickViewer(ViewerKind.Preview)),
            ("Texture Assets Folder", tools.ChooseTextureAssets),
            ("Meridian Editor (.mer)", () => OpenMeridian(null)),
            ("Experimental OCT Editor", () => tools.OpenOctEditor()),
            ("Universal Tuple Editor", () => tools.OpenTupleEditor()));

        void OpenMeridian(ArchiveItem? entry)
        {
            try
            {
                using var form = new MeridianForm();
                if (entry != null)
                    form.LoadGraph(entry.Name, FileTools.Read(archive!, entry, entry.Name, OctDocument.MaxBytes));
                form.ShowDialog(this);
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "Meridian Editor"); }
        }
        if (archive != null && selected != null && NativeFormatRegistry.ByExtension(selected.Name)?.Id == "mer" &&
            selected.Name.EndsWith(".mer", StringComparison.OrdinalIgnoreCase))
            AddSection(sections, "Selected Archive Entry", ("Edit Selected MER", () => OpenMeridian(selected)));
        if (archive != null && selected != null && NativeFormatRegistry.ByExtension(selected.Name)?.Id == "dct")
            AddSection(sections, "Selected Archive Entry", ("Edit Selected DCT", () => tools.OpenDictionaryEditor(archive, selected)));
        if (archive != null && selected != null && NativeFormatRegistry.ByExtension(selected.Name)?.Family == FormatFamily.Tuple)
            AddSection(sections, "Selected Archive Entry", ("Edit Selected Tuple", () => tools.OpenTupleEditor(archive, selected)));
        if (archive != null && selected != null && FileTools.ViewerFor(selected.Name) != ViewerKind.None)
        {
            var actions = new List<(string, Action)>
            {
                ("View Selected Archive Entry", async () => await tools.OpenMember(archive, selected))
            };
            if (FileTools.IsOct(selected.Name))
                actions.Add(("Edit Selected OCT", () => tools.OpenOctEditor(archive, selected)));
            AddSection(sections, "Selected Archive Entry", actions.ToArray());
            var selectedLabel = new Label
            {
                AutoSize = true,
                MaximumSize = new Size(340, 0),
                Text = selected.Name,
                UseMnemonic = false,
                Margin = new Padding(6, 0, 2, 6)
            };
            int labelRow = (sections.Controls.Count + sections.ColumnCount - 1) / sections.ColumnCount;
            sections.Controls.Add(selectedLabel, 0, labelRow);
            sections.SetColumnSpan(selectedLabel, sections.ColumnCount);
        }

        var footer = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            Padding = new Padding(6, 2, 6, 2)
        };
        var close = new Button { Text = "Close", AutoSize = true, DialogResult = DialogResult.Cancel };
        footer.Controls.Add(close);
        CancelButton = close;
        Controls.Add(scroll);
        Controls.Add(footer);
        Controls.Add(statusBar);
    }

    private static void AddSection(TableLayoutPanel sections, string title, params (string Label, Action Launch)[] actions)
    {
        var group = new GroupBox
        {
            Text = title,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Margin = new Padding(3, 3, 3, 8),
            Padding = new Padding(8),
            MinimumSize = new Size(340, 0),
            Anchor = AnchorStyles.Top | AnchorStyles.Left
        };
        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false
        };
        foreach (var (label, launch) in actions)
        {
            var button = new Button
            {
                Text = label,
                AutoSize = true,
                MinimumSize = new Size(280, 29),
                TextAlign = ContentAlignment.MiddleLeft,
                UseMnemonic = false
            };
            button.Click += (_, _) => launch();
            buttons.Controls.Add(button);
        }
        group.Controls.Add(buttons);
        int index = sections.Controls.Count;
        sections.Controls.Add(group, index % sections.ColumnCount, index / sections.ColumnCount);
    }
}


