using DIPlaybox.Core;

namespace DIPlaybox;

internal sealed partial class FileTools
{
    private async void Preview(string name, ArchiveService? source, ArchiveItem? member, bool isModel,
        byte[]? preloaded)
    {
        if (!owner.Enabled)
            return;
        long ownerHandle = owner.Handle.ToInt64();
        string folder = name.Replace('\\', '/');
        folder = folder[..(folder.LastIndexOf('/') + 1)];
        owner.Enabled = false;
        owner.UseWaitCursor = true;
        setStatus("Loading preview…");
        try
        {
            if (isModel)
            {
                ModelStage? stage = null;
                try
                {
                    var model = await Task.Run(() =>
                    {
                        string path = name;
                        if (member != null)
                        {
                            stage = new ModelStage(source!, member, preloaded);
                            path = stage.ModelPath;
                        }
                        else if (new FileInfo(path).Length > 64 * 1024 * 1024)
                            throw new InvalidDataException("OCT limit: 64 MiB.");
                        return DIPlaybox.Preview.PreviewApi.LoadModel(path, filename => PreviewAssets.Resolve(filename,
                            member == null ? path : null, source, folder));
                    });
                    owner.UseWaitCursor = false;
                    DIPlaybox.Preview.PreviewApi.ShowModel(name, model, ownerHandle);
                }
                finally
                {
                    stage?.Dispose();
                }
            }
            else
            {
                var texture = await Task.Run(() =>
                {
                    long size = preloaded?.LongLength ?? member?.Size ?? new FileInfo(name).Length;
                    if (size > 64 * 1024 * 1024)
                        throw new InvalidDataException("Texture limit: 64 MiB.");
                    byte[] bytes = preloaded ?? (member == null ? File.ReadAllBytes(name) : source!.Read(member));
                    byte[]? stream = null;
                    string streamWarning = "";
                    string id = Path.GetFileNameWithoutExtension(name);
                    if (!name.EndsWith(".tstream", StringComparison.OrdinalIgnoreCase) && id.Length == 16 &&
                        id.All(Uri.IsHexDigit))
                        try
                        {
                            stream = PreviewAssets.Resolve(id + ".tstream", member == null ? name : null, source,
                                folder);
                        }
                        catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException or ArgumentException)
                        {
                            streamWarning = " · stream lookup: " + ex.Message;
                        }

                    var decoded = DIPlaybox.Preview.PreviewApi.PrepareTexture(bytes, stream);
                    return decoded with
                    {
                        Format = decoded.Format + streamWarning
                    };
                });
                owner.UseWaitCursor = false;
                DIPlaybox.Preview.PreviewApi.ShowTexture(name, texture, ownerHandle);
            }

            setStatus("Preview closed. Source files unchanged.");
        }
        catch (Exception ex)
        {
            setStatus("Preview unavailable: " + ex.Message);
            showError(ex);
        }
        finally
        {
            owner.Enabled = true;
            owner.UseWaitCursor = false;
            owner.Activate();
        }
    }
}
