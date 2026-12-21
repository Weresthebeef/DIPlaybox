using System.Buffers.Binary;
using System.IO.Compression;
using System.Reflection;
using System.Text;
using DIPlaybox;
using DIPlaybox.Core;

internal static class ArchiveEditorUiSmoke
{
    public static void Run()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            string path = Path.Combine(Path.GetTempPath(), "DIPlaybox-archive-ui-" + Guid.NewGuid().ToString("N") +
                ".zip");
            try
            {
                Application.EnableVisualStyles();
                byte[] oct = Tuple(["Root", "Value"], [(1, 0, null), (0x413, 1, BitConverter.GetBytes(1f))]);
                byte[] mer = Tuple(
                    ["MNode", "Type", "LocatorNode", "BoundObjectName", "Old", "New"],
                    [
                        (1, 0, null),
                        (0x40B, 1, BitConverter.GetBytes((ushort)2)),
                        (0x40B, 3, BitConverter.GetBytes((ushort)4))
                    ]
                );
                byte[] fsb = new byte[106];
                "FSB5"u8.CopyTo(fsb);
                BinaryPrimitives.WriteInt32LittleEndian(fsb.AsSpan(4), 1);
                BinaryPrimitives.WriteInt32LittleEndian(fsb.AsSpan(8), 1);
                BinaryPrimitives.WriteInt32LittleEndian(fsb.AsSpan(12), 8);
                BinaryPrimitives.WriteInt32LittleEndian(fsb.AsSpan(16), 6);
                BinaryPrimitives.WriteInt32LittleEndian(fsb.AsSpan(20), 32);
                BinaryPrimitives.WriteInt32LittleEndian(fsb.AsSpan(24), 2);
                BinaryPrimitives.WriteUInt64LittleEndian(fsb.AsSpan(60), (16UL << 34) | (7UL << 1));
                BinaryPrimitives.WriteInt32LittleEndian(fsb.AsSpan(68), 4);
                fsb[72] = (byte)'x';
                using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
                {
                    using (var stream = zip.CreateEntry("scene.oct").Open())
                        stream.Write(oct);
                    using (var stream = zip.CreateEntry("graph.mer").Open())
                        stream.Write(mer);
                    using (var stream = zip.CreateEntry("audio.fsb").Open())
                        stream.Write(fsb);
                }

                using var session = new ArchiveEditSession(new NativeArchiveDocument(path));
                var assembly = typeof(MainForm).Assembly;
                var archiveFormType = assembly.GetType("DIPlaybox.NativeArchiveEditorForm", true)!;
                using var viewer = (Form)Activator.CreateInstance(archiveFormType, new object? [] { null })!;
                if (!Controls(viewer).OfType<Button>().Any(b => b.Text == "Save As") ||
                    !Controls(viewer).OfType<TreeView>().Any() || !Controls(viewer).OfType<RichTextBox>().Any())
                    throw new Exception("Dedicated editor is missing expected controls.");
                var field = archiveFormType.GetField("session", BindingFlags.Instance | BindingFlags.NonPublic)!;
                field.SetValue(viewer, session);
                archiveFormType.GetMethod("RefreshView", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(viewer,
                    null);
                var list = Controls(viewer).OfType<ListView>().Single();
                if (list.Items.Count != 3)
                    throw new Exception("Archive members did not populate.");
                void Exercise(string typeName, string memberName, byte[] original)
                {
                    var entry = session.Entries.Single(e => e.Name == memberName);
                    var type = assembly.GetType("DIPlaybox." + typeName, true)!;
                    Action<byte[]> stage = bytes => session.Replace(entry.Id, bytes);
                    using var form = typeName == "OctEditorForm" ? (Form)Activator.CreateInstance(type, memberName,
                        original, stage)! : (Form)Activator.CreateInstance(type, stage)!;
                    if (typeName == "MeridianForm")
                        type.GetMethod("LoadGraph")!.Invoke(form, [memberName, original]);
                    object document = type.GetField(typeName == "OctEditorForm" ? "document" : "doc",
                        BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(form)!;
                    var records =
                        (System.Collections.IEnumerable)document.GetType().GetProperty(typeName == "OctEditorForm" ? "Records" : "Rows")!.GetValue(document)!;
                    object row = records.Cast<object>().Last();
                    document.GetType().GetMethod(typeName == "OctEditorForm" ? "SetValues" : "Set")!.Invoke(document,
                        [row, typeName == "OctEditorForm" ? "2" : "New"]);
                    form.ShowInTaskbar = false;
                    form.StartPosition = FormStartPosition.Manual;
                    form.Location = new Point(-20000, -20000);
                    form.Show();
                    Application.DoEvents();
                    Controls(form).OfType<Button>().Single(b => b.Text == "Stage archive replacement").PerformClick();
                    if (session.Read(session.Entries.Single(e => e.Id == entry.Id)).SequenceEqual(original))
                        throw new Exception(typeName + " did not return a staged change.");
                }

                Exercise("OctEditorForm", "scene.oct", oct);
                Exercise("MeridianForm", "graph.mer", mer);
                var audioEntry = session.Entries.Single(e => e.Name == "audio.fsb");
                var fsbType = assembly.GetType("DIPlaybox.FsbEditorForm", true)!;
                using (var audioForm = (Form)Activator.CreateInstance(fsbType, audioEntry.Name, fsb,
                    (Action<byte[]>)(data => session.Replace(audioEntry.Id, data)))!)
                {
                    var replacementType = assembly.GetType("DIPlaybox.Core.FsbPcmBank+Replacement", true)!;
                    var replacements = (System.Collections.IDictionary)fsbType.GetField("replacements",
                        BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(audioForm)!;
                    replacements.Add(0, Activator.CreateInstance(replacementType, new byte[64], 32)!);
                    audioForm.ShowInTaskbar = false;
                    audioForm.StartPosition = FormStartPosition.Manual;
                    audioForm.Location = new Point(-20000, -20000);
                    audioForm.Show();
                    Application.DoEvents();
                    Controls(audioForm).OfType<Button>().Single(b =>
                        b.Text == "Stage archive replacement").PerformClick();
                    if (session.Read(session.Entries.Single(e => e.Id == audioEntry.Id)).SequenceEqual(fsb))
                        throw new Exception("FSB editor did not stage rebuilt bank.");
                }

                string target = path + ".copy";
                try
                {
                    session.SaveAs(target);
                    using var read = new NativeArchiveDocument(target);
                    foreach (var entry in session.Entries)
                        if (!read.Read(read.Members.Single(m =>
                            m.Item.Name == entry.Name)).SequenceEqual(session.Read(entry)))
                            throw new Exception("Native editor staged output readback mismatch.");
                }
                finally
                {
                    if (File.Exists(target))
                        File.Delete(target);
                }

                field.SetValue(viewer, null); // The smoke test owns the session.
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
            throw new Exception("Archive editor UI integration failed.", failure);
        Console.WriteLine("PASS archive editor controls, OCT, MER and FSB modal stage callbacks, archive save/readback");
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

    private static byte[] Tuple(string[] names, (int Flag, int Name, byte[]? Payload)[] records)
    {
        byte[] strings = Encoding.UTF8.GetBytes(string.Join('\0', names) + "\0");
        using var tree = new MemoryStream();
        using (var writer = new BinaryWriter(tree, Encoding.UTF8, true))
            foreach (var record in records)
            {
                writer.Write((ushort)record.Flag);
                writer.Write((ushort)record.Name);
                if (record.Payload != null)
                    writer.Write(record.Payload);
            }

        byte[] header = new byte[60];
        BinaryPrimitives.WriteUInt32LittleEndian(header, 0x45017629);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(4), 0x3F8CCCCD);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(12), strings.Length);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(16), (int)tree.Length);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(20), records.Length);
        return[..header, ..strings, ..tree.ToArray()];
    }
}
