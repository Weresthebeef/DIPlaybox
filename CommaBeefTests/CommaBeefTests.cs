using System.IO.Compression;
using System.Reflection;
using System.Text;
using DIPlaybox.Core;

internal static class CommaBeefTests
{
    static void Check(bool ok, string what)
    {
        if (!ok)
            throw new Exception(what);
    }

    [STAThread]
    static void Main(string[] args)
    {
        var dir = Directory.CreateTempSubdirectory("CommaBeef-").FullName;
        string file = Path.Combine(dir, "sample.csv");
        string csv = "ID,Name,Note\r\n001,\"A, B\",\"C\"\"D\"\r\n10,Zoë,\"Hi\nこんにちは\"\r\n2,Cat,\r\n\r\n5";
        foreach (var encoding in new Encoding[]
        {
            new UTF8Encoding(false),
            Encoding.UTF8,
            Encoding.Unicode,
            Encoding.BigEndianUnicode
        }

        )
            foreach (char sep in new[]
            {
                ',',
                '\t',
                ';',
                '|'
            }

            )
            {
                var source = DelimitedTable.Read([..encoding.GetPreamble(), ..encoding.GetBytes(csv)], file);
                Check(
                    source.Rows[1][0] == "001" && source.Rows[2][2] == "Hi\nこんにちは" && source.Rows[1][2] == "C\"D",
                    "text"
                );
                source.Write(file, Enumerable.Range(0, 6), sep);
                var result = DelimitedTable.Read(File.ReadAllBytes(file), file);
                Check(
                    result.Separator == sep && result.Encoding.GetPreamble().SequenceEqual(encoding.GetPreamble()),
                    "encoding"
                );
                Check(
                    result.Rows.Length == 6 && result.Rows.Zip(source.Rows).All(x => x.First.SequenceEqual(x.Second)),
                    "round trip"
                );
                Check(result.View(true, "", -1, 0, false).SequenceEqual(new[] { 1, 3, 5, 2, 4 }), "sort");
                Check(result.View(true, "cat", 1, -1, false).SequenceEqual(new[] { 3 }), "filter");
                result.Write(file, result.View(true, "cat", 1, -1, false).Prepend(0), sep);
                Check(DelimitedTable.Read(File.ReadAllBytes(file), file).Rows.Length == 2, "export");
            }

        foreach (string invalid in new[]
        {
            "a,\"b",
            "a,\"ok\"oops",
            "a,b\"",
            "x\0"
        }

        )
        {
            try
            {
                DelimitedTable.Read(Encoding.UTF8.GetBytes(invalid), file);
                throw new Exception("Invalid CSV accepted");
            }
            catch (InvalidDataException)
            {
            }
        }

        Console.WriteLine("PASS 16 encoding/delimiter combinations, ragged and multiline cells, sorting, filter, export, invalid input");
        ApplicationConfiguration.Initialize();
        if (args.Length == 0)
        {
            string sample = Path.Combine(dir, "records.csv");
            File.WriteAllLines(
                sample,
                new[] { "symbol,area" }.Concat(Enumerable.Range(0, 16073).Select(i =>
                    i == 10 ? "Interactable_GetAvatarRejectDialog,Audio" : $"Entry_{i},Other"))
            );
            args = [sample];
        }

        using var host = new Form
        {
            ShowInTaskbar = false,
            Opacity = 0,
            StartPosition = FormStartPosition.Manual,
            Location = new Point(-15000, -15000)
        };
        Exception? failure = null;
        host.Shown += async (_, _) =>
        {
            try
            {
                await RunChecks();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
            finally
            {
                host.Close();
            }
        };
        Application.Run(host);
        if (failure != null)
            throw new Exception("UI validation failed", failure);
        async Task RunChecks()
        {
            var type = typeof(ArchiveService).Assembly.GetType("DIPlaybox.CommaBeefForm")!;
            async Task<Form> Open(string name, ArchiveService? a = null, ArchiveItem? entry = null)
            {
                var f = (Form)Activator.CreateInstance(
                    type,
                    BindingFlags.NonPublic | BindingFlags.Instance,
                    null,
                    new object? [] { name, a, entry },
                    null
                )!;
                f.ShowInTaskbar = false;
                f.StartPosition = FormStartPosition.Manual;
                f.Location = new Point(-15000, -15000);
                f.Show();
                await Wait(() => f.Enabled && !Get<bool>(f, "busy"));
                return f;
            }

            T Get<T>(Form f, string field) => (T)type.GetField(field,
                BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(f)!;
            async Task Wait(Func<bool> check)
            {
                for (int i = 0; i < 500; i++)
                {
                    await Task.Delay(15);
                    if (check())
                        return;
                }

                throw new Exception("timeout");
            }

            using (var f = await Open(args[0]))
            {
                var grid = Get<DataGridView>(f, "grid");
                Check(grid.RowCount == 16073, "full symbol table");
                Get<TextBox>(f, "filter").Text = "Interactable_GetAvatarRejectDialog";
                await Wait(() => grid.RowCount == 1);
                Check(grid[0, 0].Value!.ToString()!.Contains("GetAvatarRejectDialog"), "filter result");
                using var image = new Bitmap(f.Width, f.Height);
                f.DrawToBitmap(image, new Rectangle(0, 0, f.Width, f.Height));
                image.Save(Path.Combine(dir, "grid.png"));
                f.Close();
            }

            File.WriteAllText(file, csv);
            using (var f = await Open(file))
            {
                var grid = Get<DataGridView>(f, "grid");
                var bar = Get<ToolStrip>(f, "bar");
                void Click(string name) => bar.Items.Cast<ToolStripItem>().First(x => x.Text == name).PerformClick();
                Get<TextBox>(f, "filter").Text = "cat";
                await Wait(() => grid.RowCount == 1);
                grid.CurrentCell = grid[1, 0];
                grid.BeginEdit(true);
                grid.EditingControl!.Text = "Fox";
                grid.EndEdit();
                await Wait(() => grid.RowCount == 0);
                Click("Undo");
                Check(grid[1, 2].Value!.ToString() == "Cat", "undo");
                Click("Redo");
                Check(grid[1, 2].Value!.ToString() == "Fox", "redo");
                Click("Save");
                await Wait(() => !Get<bool>(f, "busy"));
                Check(File.ReadAllText(file).Contains("2,Fox,"), "save");
                Click("+ Row");
                grid.EndEdit();
                Check(grid.RowCount == 6, "append");
                Click("Undo");
                f.Close();
            }

            var path = Path.Combine(dir, "test.zip");
            using (var writer = ZipFile.Open(path, ZipArchiveMode.Create))
                writer.CreateEntryFromFile(file, "tables/table.csv");
            using (var a = new ArchiveService(path))
            using (var f = await Open(a.Items[0].Name, a, a.Items[0]))
            {
                Check(Get<DataGridView>(f, "grid").RowCount == 5 && Get<string?>(f, "file") == null, "archive");
                f.Close();
            }

            Console.WriteLine("PASS UI virtual grid, 16,073 rows, filtered edit, undo/redo, save, append, archive");
        }
    }
}
