using System.Globalization;
using System.Text;

namespace DIPlaybox.Core;

// Treat cells as strings. Row arrays are immutable once published to the UI.
internal sealed record DelimitedTable(string[][] Rows, char Separator, Encoding Encoding, string Eol, bool FinalEol)
{
    internal const int MaxBytes = 128 * 1024 * 1024;
    internal const int MaxColumns = 1024;
    internal static DelimitedTable Empty() => new([["Column 1"], [""]], ',', new UTF8Encoding(false, true), "\r\n", true);
    internal static string At(string[] row, int index) => index < row.Length ? row[index] : "";
    internal static DelimitedTable Read(byte[] data, string name, char? delimiter = null)
    {
        if (data.Length > MaxBytes)
            throw new InvalidDataException("Table exceeds 128 MiB.");
        Encoding encoding = new UTF8Encoding(false, true);
        foreach (Encoding candidate in new Encoding[] { new UTF8Encoding(true,true),
            new UnicodeEncoding(false,true,true), new UnicodeEncoding(true,true,true) })
            if (data.AsSpan().StartsWith(candidate.GetPreamble()))
            {
                encoding = candidate;
                break;
            }
        int offset = encoding.GetPreamble().Length;
        string text = encoding.GetString(data, offset, data.Length - offset);
        if (text.Contains('\0'))
            throw new InvalidDataException("Binary data or unsupported encoding. Use UTF-8 or BOM-marked UTF-16.");
        char sep = delimiter ?? Detect(text, name);
        var rows = new List<string[]>();
        var row = new List<string>();
        var field = new StringBuilder();
        bool quoted = false, closed = false;
        string? eol = null;
        int cells = 0;
        void FinishField()
        {
            if (++cells > 5_000_000 || row.Count >= MaxColumns || rows.Count >= 1_000_000)
                throw new InvalidDataException("Limit exceeded (1 million records, 1,024 columns or 5 million cells).");
            row.Add(field.ToString());
            field.Clear();
            closed = false;
        }
        void FinishRecord()
        {
            FinishField();
            rows.Add(row.ToArray());
            row.Clear();
        }
        for (int i = 0; i < text.Length; i++)
        {
            char ch = text[i];
            if (quoted)
            {
                if (ch != '"')
                    field.Append(ch);
                else if (i + 1 < text.Length && text[i + 1] == '"')
                {
                    field.Append('"');
                    i++;
                }
                else
                {
                    quoted = false;
                    closed = true;
                }
            }
            else if (ch == sep)
                FinishField();
            else if (ch is '\n' or '\r')
            {
                bool pair = ch == '\r' && i + 1 < text.Length && text[i + 1] == '\n';
                eol ??= pair ? "\r\n" : ch.ToString();
                if (pair)
                    i++;
                FinishRecord();
            }
            else if (closed || (ch == '"' && field.Length != 0))
                throw new InvalidDataException($"Invalid quote in record {rows.Count + 1}. Check the delimiter.");
            else if (ch == '"')
                quoted = true;
            else
                field.Append(ch);
        }
        if (quoted)
            throw new InvalidDataException($"Unclosed quote in record {rows.Count + 1}.");
        bool final = text.EndsWith('\n') || text.EndsWith('\r');
        if (!final && text.Length != 0)
            FinishRecord();
        return new(rows.ToArray(), sep, encoding, eol ?? "\r\n", final);
    }

    private static char Detect(string text, string name)
    {
        char fallback = name.EndsWith(".tsv", StringComparison.OrdinalIgnoreCase) ? '\t' : ',';
        var counts = new Dictionary<char, int> { [fallback] = 0, [','] = 0, ['\t'] = 0, [';'] = 0, ['|'] = 0 };
        bool quote = false;
        foreach (char c in text)
        {
            if (c == '"')
                quote = !quote;
            if (quote)
                continue;
            if (c is '\n' or '\r')
                break;
            if (counts.ContainsKey(c))
                counts[c]++;
        }
        return counts.OrderByDescending(x => x.Value).First().Key;
    }

    internal int[] View(bool header, string filter, int column, int sort, bool descending)
    {
        int first = header && Rows.Length > 0 ? 1 : 0;
        IEnumerable<int> ids = Enumerable.Range(first, Rows.Length - first);
        if (filter.Length > 0)
        {
            bool Match(string value) => value.Contains(filter, StringComparison.OrdinalIgnoreCase);
            ids = ids.Where(i => column < 0 ? Rows[i].Any(Match) : Match(At(Rows[i], column)));
        }
        if (sort >= 0)
        {
            string Key(int i) => At(Rows[i], sort);
            ids = descending ? ids.OrderByDescending(Key, CompareCells.Instance) : ids.OrderBy(Key, CompareCells.Instance);
        }
        return ids.ToArray();
    }

    private sealed class CompareCells : IComparer<string>
    {
        public static readonly CompareCells Instance = new();
        public int Compare(string? a, string? b)
        {
            bool ax = decimal.TryParse(a, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal x);
            bool by = decimal.TryParse(b, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal y);
            if (ax != by)
                return ax ? -1 : 1;
            return ax ? x.CompareTo(y) : StringComparer.OrdinalIgnoreCase.Compare(a, b);
        }
    }

    internal void Write(string path, IEnumerable<int> order, char sep)
    {
        string temp = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, Path.GetRandomFileName());
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(stream, Encoding))
            {
                bool first = true;
                int cells = 0;
                char[] special = [sep, '"', '\r', '\n'];
                foreach (int index in order)
                {
                    if (!first)
                        writer.Write(Eol);
                    first = false;
                    var row = Rows[index];
                    if ((cells += row.Length) > 5_000_000)
                        throw new InvalidDataException("Output exceeds the 5 million cell limit.");
                    for (int i = 0; i < row.Length; i++)
                    {
                        if (i > 0)
                            writer.Write(sep);
                        string value = row[i];
                        if (value.IndexOfAny(special) >= 0 || (row.Length == 1 && value.Length == 0))
                        {
                            writer.Write('"');
                            writer.Write(value.Replace("\"", "\"\""));
                            writer.Write('"');
                        }
                        else
                            writer.Write(value);
                    }
                }
                if (!first && FinalEol)
                    writer.Write(Eol);
                writer.Flush();
                if (stream.Length > MaxBytes)
                    throw new InvalidDataException("Result exceeds 128 MiB.");
            }
            File.Move(temp, path, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}

