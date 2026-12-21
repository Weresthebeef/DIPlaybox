using System.IO.Compression;
using System.Reflection;
using DIPlaybox;
using DIPlaybox.Core;

internal static class CharacterWorkspaceSmoke
{
    public static void Run(string? original = null)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            string path = Path.Combine(Path.GetTempPath(), "DIPlaybox-character-" + Guid.NewGuid() + ".zip");
            try
            {
                Application.EnableVisualStyles();
                using var builder = new CharacterBuilderForm();
                if (!Controls(builder).OfType<Button>().Any(b => b.Text == "Open character ZIP"))
                    throw new Exception("Character archive launch missing.");
                using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
                {
                    foreach (string member in new[]
                    {
                        "hero.dnax",
                        "hero.oct",
                        "motions/hero_idle.oct",
                        "hero.mtb",
                        "hero_0.vbuf",
                        "hero.bent",
                        "in2_hero_toolset.lua",
                        "hero_str.fsb",
                        "english.dct",
                        "hero.dlg",
                        "hero.fev",
                        "unknown.bin"
                    }

                    )
                        using (var stream = zip.CreateEntry(member).Open())
                            stream.Write("test"u8);
                }

                var type = typeof(MainForm).Assembly.GetType("DIPlaybox.NativeArchiveEditorForm", true)!;
                using var form = (Form)Activator.CreateInstance(type, null, true)!;
                using var session = new ArchiveEditSession(new NativeArchiveDocument(path));
                type.GetField("session", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(form, session);
                type.GetMethod("RefreshView", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(form, null);
                var tree = Controls(form).OfType<TreeView>().Single();
                var list = Controls(form).OfType<ListView>().Single();
                if (list.Items.Count != 12 || tree.Nodes[0].Nodes.Count != 8 ||
                    list.Columns[2].Text != "Assigned editor")
                    throw new Exception("Character inventory grouping failed.");
                if (CharacterFileRole.Describe("motions/hero_idle.oct").Category != "Rig & animation" ||
                    CharacterFileRole.Describe("hero_str.fsb").Editor != "FSB5 Sound Bank Editor")
                    throw new Exception("Role routing failed.");
                form.ShowInTaskbar = false;
                form.StartPosition = FormStartPosition.Manual;
                form.Location = new Point(-20000, -20000);
                form.Show();
                Application.DoEvents();
                tree.SelectedNode = tree.Nodes[0].Nodes.Cast<TreeNode>().Single(n =>
                    n.Text.StartsWith("Sound & voice"));
                Application.DoEvents();
                if (list.Items.Count != 3 || !list.Items.Cast<ListViewItem>().Any(i =>
                    i.SubItems[2].Text == "FSB5 Sound Bank Editor"))
                    throw new Exception("Character category filter failed.");
                var external = new CharacterCompanion(path + ".fsb", null, "Manually associated resource", 123);
                var linked = (List<CharacterCompanion>)type.GetField("manualCompanions",
                    BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(form)!;
                linked.Add(external);
                type.GetMethod("RefreshView", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(form, null);
                Application.DoEvents();
                var associated = tree.Nodes[0].Nodes.Cast<TreeNode>().Single(n =>
                    n.Text.StartsWith("Associated resources"));
                tree.SelectedNode = associated.Nodes.Cast<TreeNode>().Single().Nodes[0];
                Application.DoEvents();
                if (list.Items.Count != 1 || list.Items[0].Tag is not CharacterCompanion ||
                    list.Items[0].SubItems[5].Text != "External")
                    throw new Exception("Associated tree resource row missing.");
                if (Controls(form).OfType<Button>().Single(b => b.Text == "Replace").Enabled ||
                    !Controls(form).OfType<Button>().Single(b => b.Text == "Open FSB5 Sound Bank Editor").Enabled)
                    throw new Exception("External selection did not isolate archive editing.");
                if (session.Entries.Count != 12)
                    throw new Exception("External resource was inserted into primary archive.");
                if (original != null)
                {
                    using var actual = new NativeArchiveDocument(original);
                    if (!actual.Members.Any(m => m.Item.Name.EndsWith(".oct", StringComparison.OrdinalIgnoreCase)))
                        throw new Exception("Original model inventory missing.");
                    string game =
                        CharacterCompanions.FindGame(original) ?? throw new Exception("Original game root not resolved.");
                    var related = CharacterCompanions.Scan(original, game);
                    if (!related.Files.Any(file => file.Evidence == "Exact MTB texture reference"))
                        throw new Exception("Exact external texture references missing.");
                    type.GetField("discoveredCompanions",
                        BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(form, related);
                    type.GetMethod("RefreshView", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(form, null);
                    Application.DoEvents();
                    if (list.Items.Count != 12 + related.Files.Count + 1)
                        throw new Exception("Combined primary and discovered inventory incorrect.");
                    using (var originalForm = (Form)Activator.CreateInstance(type, original, true)!)
                    {
                        originalForm.ShowInTaskbar = false;
                        originalForm.StartPosition = FormStartPosition.Manual;
                        originalForm.Location = new Point(-20000, -20000);
                        originalForm.Show();
                        var timeout = DateTime.UtcNow.AddSeconds(60);
                        Application.DoEvents();
                        while ((type.GetField("working",
                            BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(originalForm)is true ||
                            Controls(originalForm).OfType<TreeView>().Single().Nodes.Count == 0) &&
                            DateTime.UtcNow < timeout)
                        {
                            Application.DoEvents();
                            Thread.Sleep(20);
                        }

                        var actualTree = Controls(originalForm).OfType<TreeView>().Single();
                        var actualList = Controls(originalForm).OfType<ListView>().Single();
                        if (actualTree.Nodes[0].Text != Path.GetFileName(original) ||
                            actualList.Items.Count != actual.Members.Count + related.Files.Count)
                            throw new Exception("Automatic associated resource discovery on opening failed.");
                        var externalTree = actualTree.Nodes[0].Nodes.Cast<TreeNode>().Single(n =>
                            n.Text.StartsWith("Associated resources"));
                        actualTree.SelectedNode = externalTree.Nodes.Cast<TreeNode>().Single(n =>
                            n.Text.StartsWith("Sound & voice"));
                        Application.DoEvents();
                        if (actualList.Items.Count != related.Files.Count(f => f.Category == "Sound & voice") ||
                            actualList.Items.Cast<ListViewItem>().Any(i => i.Tag is not CharacterCompanion))
                            throw new Exception("Actual audio branch filter failed.");
                    }

                    var dna = related.Files.FirstOrDefault(f => f.Member?.EndsWith("trn_clu.dnax",
                        StringComparison.OrdinalIgnoreCase) == true);
                    if (dna == null || !related.Files.Any(f => f.Member?.Equals("in2_trn_clu.lua",
                        StringComparison.OrdinalIgnoreCase) == true) || !related.Files.Any(f =>
                        f.Member?.Equals("in2_trn_clu_toolset.lua", StringComparison.OrdinalIgnoreCase) == true))
                        throw new Exception("Original CLU related DNA or progression/toolset missing.");
                    using (var source = new ArchiveService(dna.Source))
                    {
                        var item = source.Items.Single(i => i.Name == dna.Member);
                        byte[] originalDna = source.Read(item);
                        byte[] edited = NativeDnaEditor.Edit(originalDna, new Dictionary<string,
                            string> { ["DialogID"] = "CLUTEST" });
                        if (!LuaDecoder.Analyze(edited).Source.Contains("CLUTEST"))
                            throw new Exception("Original CLU DNA compile readback failed.");
                        var dnaType = typeof(MainForm).Assembly.GetType("DIPlaybox.CharacterDnaEditorForm", true)!;
                        byte[]? stagedDna = null;
                        using var editor = (Form)Activator.CreateInstance(dnaType, dna.Member, originalDna,
                            (Action<byte[]>)(data => stagedDna = data))!;
                        var grid = Controls(editor).OfType<DataGridView>().Single();
                        var row = grid.Rows.Cast<DataGridViewRow>().Single(r =>
                            (string? )r.Cells[0].Value == "DialogID");
                        if (grid.Columns[1].ReadOnly)
                            throw new Exception("Original CLU DNA editor was inspection-only.");
                        editor.ShowInTaskbar = false;
                        editor.StartPosition = FormStartPosition.Manual;
                        editor.Location = new Point(-20000, -20000);
                        editor.Show();
                        Application.DoEvents();
                        row.Cells[1].Value = "CLUTEST";
                        Controls(editor).OfType<Button>().Single(b =>
                            b.Text == "Stage archive replacement").PerformClick();
                        if (stagedDna == null || !LuaDecoder.Analyze(stagedDna).Source.Contains("CLUTEST"))
                            throw new Exception("DNA editor staging failed.");
                    }

                    Console.WriteLine($"PASS original CLU: {actual.Members.Count} archive members; {related.Files.Count} companion candidates; DNA and progression/toolset resolved");
                    foreach (var group in related.Files.GroupBy(f => f.Evidence))
                        Console.WriteLine($"{group.Key}: {group.Count()}");
                }
            }
            catch (Exception ex)
            {
                failure = ex;
            }
            finally
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure != null)
            throw new Exception("Character workspace smoke failed.", failure);
        Console.WriteLine("PASS Character Mod Builder launch, role tree, file inventory, editor labels and category filter");
    }

    private static IEnumerable<Control> Controls(Control root)
    {
        foreach (Control child in root.Controls)
        {
            yield return child;
            foreach (var nested in Controls(child))
                yield return nested;
        }
    }
}
