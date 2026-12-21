using System.IO.Compression;
using System.Reflection;
using DIPlaybox;
using DIPlaybox.Core;
using System.Buffers.Binary;

internal static class NativeTupleUiSmoke
{
    public static void Run()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            string path = Path.Combine(Path.GetTempPath(), "DIPlaybox-tuple-smoke-" + Guid.NewGuid().ToString("N") +
                ".zip");
            try
            {
                Application.EnableVisualStyles();
                // Six bytes of record payload after a root; the scalar is a child and may be edited.
                byte[] names = "Root\0Value\0"u8.ToArray();
                byte[] tree = [1, 0, 0, 0, 0x1B, 4, 1, 0, 7];
                byte[] header = new byte[60];
                BinaryPrimitives.WriteUInt32LittleEndian(header, 0x45017629);
                BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(4), 0x3F8CCCCD);
                BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(12), names.Length);
                BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(16), tree.Length);
                BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(20), 2);
                byte[] bytes = [..header, ..names, ..tree];
                using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
                using (var stream = zip.CreateEntry("scene.bct").Open())
                    stream.Write(bytes);
                using var session = new ArchiveEditSession(new NativeArchiveDocument(path));
                var entry = session.Entries.Single();
                var assembly = typeof(MainForm).Assembly;
                var formType = assembly.GetType("DIPlaybox.UniversalTupleEditorForm", true)!;
                using var form = (Form)Activator.CreateInstance(formType, entry.Name, bytes, (Action<byte[]>)(data =>
                    session.Replace(entry.Id, data)))!;
                var doc = (NativeTupleDocument)formType.GetField("document",
                    BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(form)!;
                if (Controls(form).OfType<TreeView>().Single().Nodes.Count != 1 ||
                    Controls(form).OfType<ListView>().Count() != 2 || !Controls(form).OfType<RichTextBox>().Any())
                    throw new Exception("Universal tuple hierarchy/search/name/hex controls missing.");
                var tupleMatch = NativeFormatRegistry.Probe(bytes, bytes.Length, entry.Name);
                if (tupleMatch.Format?.EditorKind != NativeEditor.Tuple)
                    throw new Exception("Registry did not select the universal editor.");
                doc.SetValues(doc.Records[1], "-12");
                form.ShowInTaskbar = false;
                form.StartPosition = FormStartPosition.Manual;
                form.Location = new Point(-20000, -20000);
                form.Show();
                Application.DoEvents();
                Controls(form).OfType<Button>().Single(b => b.Text == "Stage archive replacement").PerformClick();
                var changed = new NativeTupleDocument(session.Read(session.Entries.Single()));
                if (changed.Values(changed.Records[1]) != "-12" || !session.Dirty)
                    throw new Exception("Universal editor did not stage the modified tuple.");
                string output = path + ".copy";
                try
                {
                    session.SaveAs(output);
                    using var read = new NativeArchiveDocument(output);
                    var roundtrip = new NativeTupleDocument(read.Read(read.Members.Single()));
                    if (roundtrip.Values(roundtrip.Records[1]) != "-12")
                        throw new Exception("Archive copy did not retain tuple edit.");
                }
                finally
                {
                    if (File.Exists(output))
                        File.Delete(output);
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
            throw new Exception("Universal tuple UI smoke failed.", failure);
        Console.WriteLine("PASS universal tuple hierarchy, registry dispatch, staged BCT replacement and archive readback");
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
