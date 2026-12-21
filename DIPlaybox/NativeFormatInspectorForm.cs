using DIPlaybox.Core;
using System.Text;

namespace DIPlaybox;

/// <summary>Read-only registry and header inspection for loose assets and archive entries.</summary>
internal sealed class NativeFormatInspectorForm : Form
{
    private readonly TextBox details = new()
    {
        Dock = DockStyle.Fill,
        Multiline = true,
        ReadOnly = true,
        ScrollBars = ScrollBars.Both,
        WordWrap = false,
        Font = new Font("Consolas", 10)
    };
    private readonly Button open = new() { Text = "Open file", AutoSize = true };
    private readonly Button catalog = new() { Text = "Format catalog", AutoSize = true };

    public NativeFormatInspectorForm()
    {
        Text = "DIPlaybox — Native Format Inspector";
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(900, 590);
        MinimumSize = new Size(520, 370);
        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(8) };
        var close = new Button { Text = "Close", AutoSize = true, DialogResult = DialogResult.Cancel };
        CancelButton = close;
        open.Click += (_, _) =>
        {
            using var dialog = new OpenFileDialog { Filter = "All files (*.*)|*.*" };
            if (dialog.ShowDialog(this) != DialogResult.OK)
                return;
            try
            {
                using var stream = File.OpenRead(dialog.FileName);
                var header = new byte[(int)Math.Min(stream.Length, NativeFormatRegistry.ProbeBytes)];
                stream.ReadExactly(header);
                ShowProbe(dialog.FileName, header, stream.Length);
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error); }
        };
        catalog.Click += (_, _) => ShowCatalog();
        var export = new Button { Text = "Export registry JSON", AutoSize = true };
        export.Click += (_, _) =>
        {
            using var dialog = new SaveFileDialog
            {
                Filter = "JSON (*.json)|*.json",
                FileName = "NativeFormatRegistry.json"
            };
            if (dialog.ShowDialog(this) != DialogResult.OK)
                return;
            try
            {
                File.WriteAllText(dialog.FileName, NativeFormatRegistry.ExportJson());
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error); }
        };
        bar.Controls.AddRange([open, catalog, export, close]);
        Controls.Add(details);
        Controls.Add(bar);
        ShowCatalog();
    }

    public void ShowProbe(string name, byte[] bytes, long length)
    {
        var header = bytes.AsSpan(0, Math.Min(bytes.Length, NativeFormatRegistry.ProbeBytes));
        var match = NativeFormatRegistry.Probe(header, length, name);
        var text = new StringBuilder();
        text.AppendLine(name);
        text.AppendLine($"File size      {length:N0} bytes");
        text.AppendLine($"Format         {match.Format?.Name ?? "Unknown"}");
        text.AppendLine($"Confidence     {match.Confidence}");
        text.AppendLine($"Byte order     {match.ByteOrder}");
        text.AppendLine($"Variant        {match.Variant}");
        text.AppendLine($"Evidence       {match.Evidence}");
        var extensionCandidates = NativeFormatRegistry.CandidatesByExtension(name);
        if (extensionCandidates.Count > 1)
            text.AppendLine($"Extension hints    {string.Join(", ", extensionCandidates.Select(candidate => candidate.Name))}");
        text.AppendLine($"Game candidates     {Candidates(match.GameCandidates)}");
        text.AppendLine($"Platform candidates {Candidates(match.PlatformCandidates)}");
        text.AppendLine("Candidates describe reviewed profiles. Exact game and platform may remain ambiguous.");
        if (match.Warning != null)
            text.AppendLine(match.Warning);
        text.AppendLine("Header identification is preliminary; the specialized codec validates the complete file.");
        if (match.Format != null)
            AppendDescriptor(text, match.Format);
        text.AppendLine();
        text.AppendLine($"Header ({header.Length} bytes)");
        for (int offset = 0; offset < header.Length; offset += 16)
            text.AppendLine($"{offset:X8}  {Convert.ToHexString(header.Slice(offset, Math.Min(16, header.Length - offset)))}");
        details.Text = text.ToString();
    }

    private static string Candidates<T>(IReadOnlyList<T> values) =>
        values.Count == 0 ? "Unknown" : string.Join(", ", values);

    private static void AppendDescriptor(StringBuilder text, FormatDescriptor format)
    {
        text.AppendLine();
        text.AppendLine($"Family         {format.Family}");
        text.AppendLine($"Signatures     {format.Signatures}");
        text.AppendLine($"Byte orders    {Candidates(format.ByteOrders)}");
        text.AppendLine($"Status         {format.ValidationStatus}");
        text.AppendLine($"Reader         {format.Reader}");
        text.AppendLine($"Writer         {format.Writer} ({format.WriteCapability})");
        text.AppendLine($"Validation     {format.Validation}");
        text.AppendLine($"Editor         {format.Editor}");
        text.AppendLine($"Extensions     {string.Join(", ", format.Extensions)}");
        text.AppendLine($"Companions     {string.Join(", ", format.Companions)}");
        text.AppendLine($"Compatibility  {format.Compatibility}");
        text.AppendLine($"Reference      {format.Reference}");
        text.AppendLine($"Contributors   {string.Join("; ", format.Contributors)}");
        text.AppendLine($"Limitations    {format.KnownLimitations}");
    }

    private void ShowCatalog()
    {
        var text = new StringBuilder("Native format catalog\r\nOpen a file to identify its header and check available tools.\r\n");
        foreach (var format in NativeFormatRegistry.Formats)
        {
            text.AppendLine();
            text.AppendLine($"--- {format.Name} [{format.Id}] ---");
            AppendDescriptor(text, format);
        }
        details.Text = text.ToString();
    }
}
