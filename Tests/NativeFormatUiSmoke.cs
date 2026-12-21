using System.IO.Compression;
using DIPlaybox;
using DIPlaybox.Core;

internal static class NativeFormatUiSmoke
{
    public static void Run()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                Application.EnableVisualStyles();
                var assembly = typeof(CharacterBuilderForm).Assembly;
                // Internal forms are located through reflection to exercise the real launcher
                // without exposing implementation types as public API.
                var inspectorType = assembly.GetType("DIPlaybox.NativeFormatInspectorForm", true)!;
                using var inspector = (Form)Activator.CreateInstance(inspectorType)!;
                byte[] header = new byte[44];
                "DICT"u8.CopyTo(header);
                header[5] = 0x20;
                header[16] = 1;
                inspectorType.GetMethod("ShowProbe")!.Invoke(inspector, new object[] { "dictionary.bin", header, (long)header.Length });
                var details = Descendants(inspector).OfType<TextBox>().Single();
                if (!details.ReadOnly || !details.Text.Contains("Localization dictionary") ||
                    !details.Text.Contains("HeaderValidated") || !details.Text.Contains("stringids*.dct"))
                    throw new Exception("Format inspector did not show read-only dictionary evidence.");

                string temp = Path.Combine(Path.GetTempPath(), $"DIPlaybox-format-smoke-{Guid.NewGuid():N}.zip");
                try
                {
                    using (var stream = ZipFile.Open(temp, ZipArchiveMode.Create))
                    using (var entry = stream.CreateEntry("dictionary.bin").Open()) entry.Write(header);
                    using var archive = new ArchiveService(temp);
                    var toolboxType = assembly.GetType("DIPlaybox.FilesToolboxForm", true)!;
                    using var toolbox = (Form)Activator.CreateInstance(toolboxType, archive, archive.Items.Single(), (Action<string>)(_ => { }))!;
                    var labels = Descendants(toolbox).OfType<Button>().Select(button => button.Text).ToArray();
                    foreach (string label in new[] { "Inspect Selected Format", "Native Format Inspector", "Character Mod Builder", "Lua Viewer (Open Lua)", "FSB5 Sound Bank Editor", "Experimental OCT Editor" })
                        if (!labels.Contains(label)) throw new Exception($"Toolbox button missing: {label}");
                }
                finally { if (File.Exists(temp)) File.Delete(temp); }
            }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure != null) throw new Exception("Native format UI smoke failed.", failure);
        Console.WriteLine("PASS native format inspector and toolbox archive-entry integration");
    }

    private static IEnumerable<Control> Descendants(Control control)
    {
        foreach (Control child in control.Controls)
        {
            yield return child;
            foreach (Control nested in Descendants(child)) yield return nested;
        }
    }
}
