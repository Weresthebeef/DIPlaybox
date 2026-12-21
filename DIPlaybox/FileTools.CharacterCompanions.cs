using DIPlaybox.Core;

namespace DIPlaybox;

internal sealed partial class FileTools
{
    /// <summary>Open a linked source independently, preserving its own archive or loose-file save workflow.</summary>
    public async Task OpenCharacterCompanion(CharacterCompanion item, bool edit)
    {
        if (item.IsArchive)
        {
            using var workspace = new NativeArchiveEditorForm(item.Source, true, item.Member);
            workspace.ShowDialog(owner);
            return;
        }

        owner.Enabled = false;
        owner.UseWaitCursor = true;
        byte[] bytes;
        try
        {
            bytes = await Task.Run(() => Read(null, null, item.Source, 256 * 1024 * 1024));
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
            return;
        var match = NativeFormatRegistry.Probe(bytes.AsSpan(0, Math.Min(bytes.Length, NativeFormatRegistry.ProbeBytes)),
            bytes.Length, item.Name);
        if (edit && Path.GetExtension(item.Name).Equals(".dnax", StringComparison.OrdinalIgnoreCase) &&
            match.Format?.EditorKind == NativeEditor.Lua)
        {
            using var editor = new CharacterDnaEditorForm(item.Source, bytes, null);
            editor.ShowDialog(owner);
            return;
        }

        if (match.Format?.EditorKind == NativeEditor.Fsb)
        {
            using var editor = new FsbEditorForm(item.Source, bytes);
            editor.ShowDialog(owner);
            return;
        }

        if (match.Format?.EditorKind == NativeEditor.Audio && !Path.GetExtension(item.Name).Equals(".fev",
            StringComparison.OrdinalIgnoreCase))
        {
            using var editor = new AudioConverterForm(item.Source, bytes);
            editor.ShowDialog(owner);
            return;
        }

        if (edit && match.HasBinaryEvidence && match.Format?.Family == FormatFamily.Tuple)
        {
            using var editor = new UniversalTupleEditorForm(item.Source, bytes);
            editor.ShowDialog(owner);
            return;
        }

        if (edit && match.HasBinaryEvidence && match.Format?.Id == "dct")
        {
            using var editor = new NativeDictionaryEditorForm(item.Source, bytes);
            editor.ShowDialog(owner);
            return;
        }

        if (match.Format?.EditorKind == NativeEditor.Table)
        {
            using var editor = new CommaBeefForm(item.Source);
            editor.ShowDialog(owner);
            return;
        }

        if (OpenBytes(item.Source, bytes))
            return;
        using var inspector = new NativeFormatInspectorForm();
        inspector.ShowProbe(item.Source, bytes, bytes.Length);
        inspector.ShowDialog(owner);
    }
}
