using DIPlaybox.Core;

namespace DIPlaybox;

internal enum ViewerKind
{
    None, Lua, Resource, Preview
}

internal sealed partial class FileTools(Form owner, Action<string> setStatus, Action<Exception> showError)
{
    internal static ViewerKind ViewerFor(string path) =>
        ToViewer(NativeFormatRegistry.ByExtension(path)?.Viewer ?? NativeViewer.None);

    private static ViewerKind ToViewer(NativeViewer viewer) => viewer switch
    {
        NativeViewer.Lua => ViewerKind.Lua,
        NativeViewer.Resource => ViewerKind.Resource,
        NativeViewer.Preview => ViewerKind.Preview,
        _ => ViewerKind.None
    };

    private static FormatMatch InspectLoose(string path)
    {
        using var stream = File.OpenRead(path);
        byte[] header = new byte[(int)Math.Min(stream.Length, NativeFormatRegistry.ProbeBytes)];
        stream.ReadExactly(header);
        return NativeFormatRegistry.Probe(header, stream.Length, path);
    }

    internal static bool IsOct(string path) =>
        NativeFormatRegistry.ByExtension(path)?.Id == "oct";

    public bool OpenLoose(string path)
    {
        // Let the existing archive opener handle filesystem failures on non-viewable paths.
        if (!File.Exists(path))
            return false;
        try
        {
            var match = InspectLoose(path);
            return OpenViewer(path, ToViewer(match.Format?.Viewer ?? NativeViewer.None), null, null, match);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (ViewerFor(path) == ViewerKind.None)
                return false;
            showError(ex);
            return true;
        }
    }

    public async Task<bool> OpenMember(ArchiveService archive, ArchiveItem item)
    {
        var hintedViewer = ViewerFor(item.Name);
        if (item.Size > OctDocument.MaxBytes)
            return OpenViewer(item.Name, hintedViewer, archive, item);
        // Archive members need decompression to inspect their content. Read once, off the UI thread,
        // and keep the owning archive alive by disabling its owner during the operation.
        byte[] data;
        owner.Enabled = false;
        owner.UseWaitCursor = true;
        try
        {
            data = await Task.Run(() => Read(archive, item, item.Name, OctDocument.MaxBytes));
        }
        catch (Exception ex)
        {
            if (hintedViewer == ViewerKind.None)
                return false;
            if (!owner.IsDisposed)
                showError(ex);
            return true;
        }
        finally
        {
            if (!owner.IsDisposed)
            {
                owner.Enabled = true;
                owner.UseWaitCursor = false;
            }
        }
        if (owner.IsDisposed)
            return true;
        var match = NativeFormatRegistry.Probe(data.AsSpan(0, Math.Min(data.Length, NativeFormatRegistry.ProbeBytes)), data.Length, item.Name);
        return OpenViewer(item.Name, ToViewer(match.Format?.Viewer ?? NativeViewer.None), archive, item, match, data);
    }

    public bool OpenBytes(string name, byte[] bytes, ArchiveService? archive = null, ArchiveItem? member = null)
    {
        var match = NativeFormatRegistry.Probe(bytes.AsSpan(0, Math.Min(bytes.Length, NativeFormatRegistry.ProbeBytes)), bytes.Length, name);
        return OpenViewer(name, ToViewer(match.Format?.Viewer ?? NativeViewer.None), archive, member, match, bytes);
    }

    public void PickViewer(ViewerKind kind)
    {
        string filter = kind switch
        {
            ViewerKind.Lua => "Lua / configuration|*.lua;*.luac;*.dnax;*.sx",
            ViewerKind.Resource => "BENT / MTB|*.bent;*.mtb",
            ViewerKind.Preview => "Textures / OCT models|*.tbody;*.tstream;*.dds;*.png;*.oct",
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
        using var dialog = new OpenFileDialog { Filter = filter + "|All files (*.*)|*.*" };
        if (dialog.ShowDialog(owner) == DialogResult.OK)
        {
            try
            {
                var match = InspectLoose(dialog.FileName);
                var detected = ToViewer(match.Format?.Viewer ?? NativeViewer.None);
                // Explicit viewer selection remains available for unknown or headerless variants.
                OpenViewer(dialog.FileName, detected == ViewerKind.None ? kind : detected, null, null, match);
            }
            catch (Exception ex) { showError(ex); }
        }
    }

    public void OpenDictionaryEditor(ArchiveService? archive = null, ArchiveItem? item = null)
    {
        try
        {
            using var editor = archive != null && item != null
                ? new NativeDictionaryEditorForm(item.Name, Read(archive, item, item.Name, NativeDictionaryDocument.MaxBytes), archive: archive)
                : new NativeDictionaryEditorForm();
            editor.ShowDialog(owner);
        }
        catch (Exception ex) { showError(ex); }
    }

    public void OpenTupleEditor(ArchiveService? archive = null, ArchiveItem? item = null)
    {
        try
        {
            using var editor = archive != null && item != null
                ? new UniversalTupleEditorForm(item.Name, Read(archive, item, item.Name, NativeTupleDocument.MaxBytes))
                : new UniversalTupleEditorForm();
            editor.ShowDialog(owner);
        }
        catch (Exception ex) { showError(ex); }
    }

    public void OpenOctEditor(ArchiveService? archive = null, ArchiveItem? item = null)
    {
        try
        {
            using var editor = archive != null && item != null
                ? new OctEditorForm(item.Name, Read(archive, item, item.Name, OctDocument.MaxBytes))
                : new OctEditorForm();
            editor.ShowDialog(owner);
        }
        catch (Exception ex) { showError(ex); }
    }

    public void ChooseTextureAssets()
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = "Choose game root, assets, or extracted textures folder",
            SelectedPath = PreviewAssets.Root
        };
        if (dialog.ShowDialog(owner) != DialogResult.OK)
            return;
        try
        {
            PreviewAssets.SetRoot(dialog.SelectedPath);
            setStatus("Texture lookup: " + dialog.SelectedPath);
        }
        catch (Exception ex) { showError(ex); }
    }

    private bool OpenViewer(string path, ViewerKind kind, ArchiveService? archive, ArchiveItem? item,
        FormatMatch? match = null, byte[]? data = null)
    {
        if (kind == ViewerKind.None)
        {
            if (match?.HasBinaryEvidence == true && match.Format?.Id == "dct")
            {
                try
                {
                    new NativeDictionaryEditorForm(path, ReadForViewer(data, archive, item, path, NativeDictionaryDocument.MaxBytes), archive: archive).Show(owner);
                }
                catch (Exception ex) { showError(ex); }
                return true;
            }
            if (match?.HasBinaryEvidence != true || match.Format?.Family != FormatFamily.Tuple)
                return false;
            try
            {
                new UniversalTupleEditorForm(path, ReadForViewer(data, archive, item, path, NativeTupleDocument.MaxBytes)).Show(owner);
            }
            catch (Exception ex) { showError(ex); }
            return true;
        }
        if (kind == ViewerKind.Preview)
        {
            Preview(path, archive, item, match?.Format?.Id == "oct" || match == null && IsOct(path), data);
            return true;
        }

        try
        {
            string title = archive == null ? Path.GetFileName(path)
                : Path.GetFileName(archive.PathName) + " :: " + path;
            if (kind == ViewerKind.Lua)
                new LuaViewerForm(title, ReadForViewer(data, archive, item, path, LuaDecoder.MaximumBytes),
                    archive?.PathName ?? path).Show(owner);
            else
                new ResourceViewerForm(title, ReadForViewer(data, archive, item, path, OctDocument.MaxBytes)).Show(owner);
        }
        catch (Exception ex) { showError(ex); }
        return true;
    }

    private static byte[] ReadForViewer(byte[]? data, ArchiveService? archive, ArchiveItem? item, string path, int limit)
    {
        if (data == null)
            return Read(archive, item, path, limit);
        if (data.Length > limit)
            throw new InvalidDataException($"Viewer limit is {limit / (1024 * 1024)} MiB per file.");
        return data;
    }

    internal static byte[] Read(ArchiveService? archive, ArchiveItem? item, string path, int limit)
    {
        if ((item?.Size ?? new FileInfo(path).Length) > limit)
            throw new InvalidDataException($"Viewer limit is {limit / (1024 * 1024)} MiB per file.");
        return item == null ? File.ReadAllBytes(path) : archive!.Read(item);
    }
}

