using System.Drawing;
using System.Text;

namespace DIPlaybox.Core;

public sealed class CharacterAssets
{
    public string Game
    {
        get;
    }

    private readonly string extracted;
    public CharacterAssets(CharacterProject p)
    {
        Game = Path.GetFullPath(p.GameFolder);
        extracted = p.ExtractedAssetsFolder;
    }

    public string Effective(string relative)
    {
        string found = Path.Combine(Game, "assets", relative.Replace('/', Path.DirectorySeparatorChar));
        string mods = Path.Combine(Game, "mods");
        if (Directory.Exists(mods))
            foreach (string dir in Directory.GetDirectories(mods).OrderBy(Path.GetFileName, StringComparer.Ordinal))
            {
                string name = Path.GetFileName(dir);
                if (name.StartsWith('.') || name.StartsWith('_'))
                    continue;
                // Matches the installed loader's archive override discovery; no Lua is executed.
                foreach (string prefix in new[]
                {
                    "",
                    "assets"
                }

                )
                {
                    string candidate = Path.Combine(dir, prefix, relative.Replace('/', Path.DirectorySeparatorChar));
                    if (File.Exists(candidate))
                        found = candidate;
                }
            }

        return found;
    }

    public byte[] ReadMember(string archive, string relative)
    {
        using var a = new ArchiveService(Effective(archive));
        string leaf = Path.GetFileName(relative);
        var hits = a.Items.Where(i => i.Name.Equals(relative, StringComparison.OrdinalIgnoreCase) || i.Name.Equals(leaf,
            StringComparison.OrdinalIgnoreCase)).ToArray();
        if (hits.Length != 1)
            throw new InvalidDataException($"Missing or ambiguous {relative} in {archive}.");
        return a.Read(hits[0]);
    }

    public string MemberName(string archive, string relative)
    {
        using var a = new ArchiveService(Effective(archive));
        string leaf = Path.GetFileName(relative);
        return a.Items.Single(i => i.Name.Equals(relative, StringComparison.OrdinalIgnoreCase) || i.Name.Equals(leaf,
            StringComparison.OrdinalIgnoreCase)).Name;
    }

    public byte[] Texture(string id)
    {
        string effective = Effective("textures/" + id + ".tbody");
        if (File.Exists(effective))
            return File.ReadAllBytes(effective);
        foreach (string dir in new[]
        {
            extracted,
            Path.Combine(Game, "assets")
        }.Where(Directory.Exists))
            foreach (string path in new[]
            {
                Path.Combine(dir, "textures", id + ".tbody"),
                Path.Combine(dir, id + ".tbody")
            }

            )
                if (File.Exists(path))
                    return File.ReadAllBytes(path);
        string archive = "textures/" + id[..2] + ".zip";
        if (File.Exists(Effective(archive)))
            return ReadMember(archive, id + ".tbody");
        throw new FileNotFoundException("Portrait texture not found: " + id);
    }

    public static byte[] Descriptor(string name, string id)
    {
        byte[] text = Encoding.UTF8.GetBytes(name.ToLowerInvariant() + "\0");
        int first = (36 + text.Length + 3) & ~3, total = (first + 12 + 15) & ~15;
        byte[] b = new byte[total];
        using var ms = new MemoryStream(b);
        using var w = new BinaryWriter(ms);
        w.Write(Encoding.ASCII.GetBytes("BNDL"));
        w.Write(1);
        w.Write(total);
        w.Write(1);
        w.Write(Encoding.ASCII.GetBytes("TEXB"));
        w.Write(3);
        w.Write(total - 16);
        w.Write(1);
        w.Write(text.Length);
        w.Write(text);
        ms.Position = first;
        w.Write(Convert.FromHexString(id));
        return b;
    }

    public static string TextureId(byte[] descriptor)
    {
        if (descriptor.Length < 48 || Encoding.ASCII.GetString(descriptor, 0, 4) != "BNDL" ||
            Encoding.ASCII.GetString(descriptor, 16, 4) != "TEXB" || BitConverter.ToUInt32(descriptor, 28) != 1)
            throw new InvalidDataException("Portrait must be a PC single-texture TEXB material.");
        int first = (36 + checked((int)BitConverter.ToUInt32(descriptor, 32)) + 3) & ~3;
        if (first + 12 > descriptor.Length)
            throw new InvalidDataException("Truncated portrait descriptor.");
        return Convert.ToHexString(descriptor, first, 8).ToLowerInvariant();
    }

    public static byte[] AliasDescriptor(byte[] original, string name)
    {
        byte[] alias = Descriptor(name, TextureId(original));
        int oldOffset = (36 + checked((int)BitConverter.ToUInt32(original, 32)) + 3) & ~3;
        int newOffset = (36 + checked((int)BitConverter.ToUInt32(alias, 32)) + 3) & ~3;
        original.AsSpan(oldOffset + 8, 4).CopyTo(alias.AsSpan(newOffset + 8, 4));
        return alias;
    }

    public static byte[] PortraitDds(string image)
    {
        using var src = Image.FromFile(image);
        using var bitmap = new Bitmap(128, 128);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.Clear(Color.Transparent);
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            float scale = Math.Min(128f / src.Width, 128f / src.Height);
            float w = src.Width * scale, h = src.Height * scale;
            g.DrawImage(src, (128 - w) / 2, (128 - h) / 2, w, h);
        }

        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms);
        bw.Write(Encoding.ASCII.GetBytes("DDS "));
        bw.Write(124);
        bw.Write(0x100fu);
        bw.Write(128);
        bw.Write(128);
        bw.Write(512);
        bw.Write(0);
        bw.Write(0);
        bw.Write(new byte[44]);
        bw.Write(32);
        bw.Write(0x41);
        bw.Write(0);
        bw.Write(32);
        bw.Write(0x00ff0000);
        bw.Write(0x0000ff00);
        bw.Write(0x000000ff);
        bw.Write(0xff000000u);
        bw.Write(0x1000);
        bw.Write(new byte[16]);
        for (int y = 0; y < 128; y++)
            for (int x = 0; x < 128; x++)
            {
                Color c = bitmap.GetPixel(x, y);
                bw.Write(c.B);
                bw.Write(c.G);
                bw.Write(c.R);
                bw.Write(c.A);
            }

        return ms.ToArray();
    }
}
