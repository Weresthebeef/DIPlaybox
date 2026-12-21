using System.Buffers.Binary;
using System.IO.Compression;
using System.Reflection;
using DIPlaybox;
using DIPlaybox.Core;

internal static class NativeDictionaryUiSmoke
{
    public static void Run()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".zip");
            string output = path + ".copy";
            try
            {
                Application.EnableVisualStyles();
                // One key in slot 1, a two-slot table, and an empty-first UTF-8 pool.
                byte[] bytes = new byte[61];
                "DICT"u8.CopyTo(bytes);
                void W(int offset, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(offset), value);
                W(4, 0x2000);
                W(8, 0x99fc0d82);
                W(12, 0x13);
                W(16, 2);
                W(20, 1);
                W(24, 31);
                W(44, 1);
                W(48, 8);
                "abc"u8.CopyTo(bytes.AsSpan(57));
                using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
                using (var stream = zip.CreateEntry("english.dct").Open())
                    stream.Write(bytes);
                using var session = new ArchiveEditSession(new NativeArchiveDocument(path));
                var entry = session.Entries.Single();
                var type = typeof(MainForm).Assembly.GetType("DIPlaybox.NativeDictionaryEditorForm", true)!;
                using var form = (Form)Activator.CreateInstance(
                    type,
                    entry.Name,
                    bytes,
                    (Action<byte[]>)(data => session.Replace(entry.Id, data)),
                    session.Document.Archive
                )!;
                form.ShowInTaskbar = false;
                form.StartPosition = FormStartPosition.Manual;
                form.Location = new Point(-20000, -20000);
                form.Show();
                Application.DoEvents();
                var list = Controls(form).OfType<ListView>().Single();
                if (list.VirtualListSize != 1)
                    throw new Exception("DICT editor rows missing.");
                list.SelectedIndices.Add(0);
                Application.DoEvents();
                Controls(form).OfType<TextBox>().Single(x => x.Multiline).Text = "Edited translation";
                Controls(form).OfType<Button>().Single(x => x.Text == "Apply translation").PerformClick();
                Controls(form).OfType<Button>().Single(x => x.Text == "Stage archive replacement").PerformClick();
                if (new NativeDictionaryDocument(session.Read(session.Entries.Single())).Value(1) != "Edited translation")
                    throw new Exception("DCT staging failed.");
                session.SaveAs(output);
                using var read = new NativeArchiveDocument(output);
                if (new NativeDictionaryDocument(read.Read(read.Members.Single())).Value(1) != "Edited translation")
                    throw new Exception("DCT archive readback failed.");
            }
            catch (Exception ex)
            {
                failure = ex;
            }
            finally
            {
                if (File.Exists(path))
                    File.Delete(path);
                if (File.Exists(output))
                    File.Delete(output);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure != null)
            throw new Exception("DCT UI smoke failed.", failure);
        Console.WriteLine("PASS dictionary editor selection, translation application, staging and archive readback");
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
