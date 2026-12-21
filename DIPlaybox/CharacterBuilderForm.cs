using DIPlaybox.Core;
using DIPlaybox.Preview;

namespace DIPlaybox;

public sealed class CharacterBuilderForm : Form
{
    private CharacterProject project = new();
    private readonly PropertyGrid properties = new()
    {
        Dock = DockStyle.Fill,
        HelpVisible = true,
        ToolbarVisible = false,
        PropertySort = PropertySort.Categorized
    };
    private readonly TextBox includes = Multiline(), files = Multiline(), dependencies = Multiline();
    private readonly TextBox log = new()
    {
        Dock = DockStyle.Fill,
        Multiline = true,
        ReadOnly = true,
        ScrollBars = ScrollBars.Vertical
    };
    private readonly FlowLayoutPanel commands = new()
    {
        Dock = DockStyle.Top,
        AutoSize = true,
        WrapContents = true
    };
    private bool busy;
    private static TextBox Multiline() => new()
    {
        Dock = DockStyle.Fill,
        Multiline = true,
        AcceptsReturn = true,
        ScrollBars = ScrollBars.Both,
        WordWrap = false
    };
    public CharacterBuilderForm()
    {
        Text = "DIPlaybox — Character Mod Builder";
        Width = 1040;
        Height = 830;
        MinimumSize = new(780, 650);
        StartPosition = FormStartPosition.CenterParent;
        var tabs = new TabControl
        {
            Dock = DockStyle.Fill
        };
        var settings = new TabPage("Character settings");
        settings.Controls.Add(properties);
        tabs.TabPages.Add(settings);
        TabPage Editor(string title, string hint, TextBox box)
        {
            var t = new TabPage(title);
            t.Controls.Add(box);
            t.Controls.Add(new Label { Text = hint, Dock = DockStyle.Top, Height = 48, Padding = new Padding(8) });
            tabs.TabPages.Add(t);
            return t;
        }

        Editor(
            "Preload includes",
            "One existing DataMap include per line, e.g. vehicle_avatarcar.auto|Include. Use the matching native character family.",
            includes
        );
        Editor(
            "Preload files",
            "One extra preload record per line. DNA, model Entity and the selected progression file are added automatically.",
            files
        );
        Editor(
            "Audio dependencies",
            "Existing bank/dependency filenames, one per line. .dbnk checks use English resources. Installing backs up startup tables; gameplay playback still needs testing.",
            dependencies
        );
        var output = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 145
        };
        output.Controls.Add(log);
        var notice = new Label
        {
            Text = "Open native character archives or build unlock mods for existing PC characters.",
            Dock = DockStyle.Top,
            Height = 36,
            Padding = new Padding(8)
        };
        Add("Open character ZIP", () => OpenCharacterArchive());
        Add("Blank project", () => Set(new()));
        Add("Luigi preset", () => Preset("luigi"));
        Add("Chick Hicks preset", () => Preset("chickhicks"));
        Add("Load project", LoadProject);
        Add("Save project", SaveProject);
        Add("Game folder", () => Folder(false));
        Add("Extracted assets", () => Folder(true));
        Add("Choose portrait image", Portrait);
        Add("Clear image", () =>
        {
            project.PortraitImageFile = "";
            properties.Refresh();
        });
        Add("Preview portrait", PreviewPortrait);
        Add("Validate", () => Run(() => string.Join(Environment.NewLine, CharacterModBuilder.Validate(project))));
        Add("Export mod ZIP", Export);
        Add("Install exported ZIP", Install);
        Add("Restore backup", Restore);
        Controls.Add(tabs);
        Controls.Add(output);
        Controls.Add(commands);
        Controls.Add(notice);
        Set(project);
        FormClosing += (_, e) =>
        {
            if (busy)
            {
                e.Cancel = true;
                log.Text = "Please wait for the current export or installation to finish.";
            }
        };
    }

    private void Add(string label, Action action)
    {
        var b = new Button
        {
            Text = label,
            AutoSize = true,
            Margin = new Padding(4)
        };
        b.Click += (_, _) =>
        {
            if (busy)
                return;
            try
            {
                Sync();
                action();
            }
            catch (Exception ex)
            {
                log.Text = ex.Message;
                MessageBox.Show(this, ex.Message, "Character builder", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        };
        commands.Controls.Add(b);
    }

    private void OpenCharacterArchive()
    {
        using var dialog = new OpenFileDialog
        {
            Filter = "Character ZIP archives|*.zip|All files|*.*",
            Title = "Open character asset archive"
        };
        if (Directory.Exists(project.GameFolder))
        {
            string folder = Path.Combine(project.GameFolder, "assets", "characters");
            if (Directory.Exists(folder))
                dialog.InitialDirectory = folder;
        }

        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;
        using var workspace = new NativeArchiveEditorForm(dialog.FileName, true, null, project.GameFolder);
        workspace.ShowDialog(this);
    }

    private void Sync()
    {
        properties.Refresh();
        project.PreloadIncludes = includes.Text;
        project.PreloadFiles = files.Text;
        project.AudioDependencies = dependencies.Text;
    }

    private void Set(CharacterProject p)
    {
        project = p;
        properties.SelectedObject = p;
        includes.Text = p.PreloadIncludes;
        files.Text = p.PreloadFiles;
        dependencies.Text = p.AudioDependencies;
        log.Text = "Choose a preset or enter an existing actor, then set the game folder. Save projects to reuse the settings.";
    }

    private void Preset(string name)
    {
        var p = CharacterProject.Cars(name);
        p.GameFolder = project.GameFolder;
        p.ExtractedAssetsFolder = project.ExtractedAssetsFolder;
        Set(p);
    }

    private void Folder(bool extracted)
    {
        using var d = new FolderBrowserDialog
        {
            Description =
                extracted ? "Choose extracted assets folder" : "Choose game folder containing DisneyInfinity3.exe",
            SelectedPath = extracted ? project.ExtractedAssetsFolder : project.GameFolder
        };
        if (d.ShowDialog(this) == DialogResult.OK)
        {
            if (extracted)
                project.ExtractedAssetsFolder = d.SelectedPath;
            else
                project.GameFolder = d.SelectedPath;
            properties.Refresh();
        }
    }

    private void Portrait()
    {
        using var d = new OpenFileDialog
        {
            Filter = "Portrait images|*.png;*.jpg;*.jpeg;*.bmp"
        };
        if (d.ShowDialog(this) == DialogResult.OK)
        {
            project.PortraitImageFile = d.FileName;
            properties.Refresh();
        }
    }

    private void PreviewPortrait()
    {
        byte[] data;
        if (project.PortraitImageFile != "")
            data = CharacterAssets.PortraitDds(project.PortraitImageFile);
        else
        {
            var a = new CharacterAssets(project);
            byte[] descriptor = a.ReadMember("ui/icons/icons.zip", project.PortraitResource + ".mtb");
            data = a.Texture(CharacterAssets.TextureId(descriptor));
        }

        PreviewApi.ShowTexture(project.DisplayName + " portrait", PreviewApi.PrepareTexture(data, null),
            Handle.ToInt64());
    }

    private void LoadProject()
    {
        using var d = new OpenFileDialog
        {
            Filter = "Character projects|*.json"
        };
        if (d.ShowDialog(this) == DialogResult.OK)
            Set(CharacterProject.Load(d.FileName));
    }

    private void SaveProject()
    {
        using var d = new SaveFileDialog
        {
            Filter = "Character projects|*.json",
            FileName = "character-project.json"
        };
        if (d.ShowDialog(this) == DialogResult.OK)
        {
            project.Save(d.FileName);
            log.Text = "Project saved: " + d.FileName;
        }
    }

    private void Export()
    {
        using var d = new SaveFileDialog
        {
            Filter = "CrabeLoader character package|*.zip",
            FileName = CharacterModBuilder.Folder(project) + ".zip"
        };
        if (d.ShowDialog(this) == DialogResult.OK)
            Run(() => "Exported " + d.FileName + Environment.NewLine + string.Join(Environment.NewLine,
                CharacterModBuilder.Export(project, d.FileName)) + Environment.NewLine +
                "Use Install exported ZIP to apply this package and any startup dependency changes.");
    }

    private void Install()
    {
        using var d = new OpenFileDialog
        {
            Filter = "DIPlaybox character package|*.zip"
        };
        if (d.ShowDialog(this) == DialogResult.OK)
        {
            if (project.GameFolder == "")
            {
                Folder(false);
                if (project.GameFolder == "")
                    return;
            }

            Run(() => "Installed. Restart the game, enter a Toy Box, open F5 and choose Play as " +
                project.DisplayName + "." + Environment.NewLine + "Backup: " + CharacterModInstaller.Install(d.FileName,
                project.GameFolder) + Environment.NewLine + "Gameplay has not been verified by this tool.");
        }
    }

    private void Restore()
    {
        if (project.GameFolder == "")
        {
            Folder(false);
            if (project.GameFolder == "")
                return;
        }

        using var d = new OpenFileDialog
        {
            Filter = "Installation receipt|installation.json",
            InitialDirectory = Path.Combine(project.GameFolder, ".di-playbox-backups")
        };
        if (d.ShowDialog(this) == DialogResult.OK)
            Run(() =>
            {
                CharacterModInstaller.Restore(d.FileName, project.GameFolder);
                return "Previous mod and audio tables restored. Restart the game.";
            });
    }

    private async void Run(Func<string> action)
    {
        busy = true;
        commands.Enabled = false;
        properties.Enabled = false;
        UseWaitCursor = true;
        log.Text = "Working…";
        try
        {
            log.Text = await Task.Run(action);
        }
        catch (Exception ex)
        {
            log.Text = ex.ToString();
            MessageBox.Show(this, ex.Message, "Character builder", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            UseWaitCursor = false;
            busy = false;
            commands.Enabled = true;
            properties.Enabled = true;
        }
    }
}
