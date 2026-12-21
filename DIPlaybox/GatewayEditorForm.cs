using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using DIPlaybox.Core;

namespace DIPlaybox;

/// <summary>
/// Non-destructive Gateway research workbench. This intentionally does not
/// rewrite game archives or silently patch an installed game.
/// </summary>
public sealed class GatewayEditorForm : Form
{
    private readonly TextBox source = new()
    {
        Dock = DockStyle.Fill,
        Multiline = true,
        ScrollBars = ScrollBars.Both,
        AcceptsTab = true,
        WordWrap = false,
        Font = new Font("Consolas", 10),
        BackColor = Color.FromArgb(27, 30, 37),
        ForeColor = Color.Gainsboro
    };
    private readonly TextBox input = new()
    {
        Dock = DockStyle.Fill,
        Multiline = true,
        ScrollBars =
        ScrollBars.Vertical
    };
    private readonly TextBox plain = new()
    {
        Dock = DockStyle.Fill,
        Multiline = true,
        ScrollBars =
        ScrollBars.Vertical
    };
    private readonly TextBox result = new()
    {
        Dock = DockStyle.Fill,
        Multiline = true,
        ScrollBars = ScrollBars.Vertical,
        ReadOnly = true
    };
    private readonly TextBox output = new()
    {
        Dock = DockStyle.Fill,
        Multiline = true,
        ScrollBars = ScrollBars.Vertical,
        ReadOnly = true
    };
    private readonly TextBox compilerPath = new()
    {
        Width = 350,
        PlaceholderText =
        "Bundled Tools\\luac5.1.exe (or choose a compiler)"
    };
    private readonly ComboBox profile = new() { Width = 280, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly Label fileLabel = new() { Dock = DockStyle.Top, Height = 43, Padding = new Padding(8) };
    private string? openedPath;
    private byte[]? originalBytecode;
    private bool busy;

    public GatewayEditorForm()
    {
        Text = "DI Playbox — Gateway Editor (experimental)";
        Width = 1230;
        Height = 835;
        StartPosition = FormStartPosition.CenterParent;

        profile.Items.AddRange(new object[]
        {
            "DI3 research codec — unverified on DI2",
            "DI2 — codec not validated (disabled)"
        });
        profile.SelectedIndex = 0;
        profile.SelectedIndexChanged += (_, _) =>
        {
            if (profile.SelectedIndex != 0)
                MessageBox.Show(
                    this,
                    "The DI2 Gateway encryption profile has not been verified. String transforms are disabled for this selection.",
                    "DI2 research"
                );
        };
        var toolbar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 47,
            Padding = new Padding(5),
            AutoScroll = true,
            WrapContents = false
        };
        Add(toolbar, "Open Lua", (_, _) => OpenLua());
        Add(toolbar, "Decompile (unluac)", async (_, _) => await DecompileAsync());
        Add(
            toolbar,
            "Edit compiled constants (native)",
            (_, _) => { using var editor = new LuaBytecodeStringsForm(openedPath); editor.ShowDialog(this); }
        );
        Add(toolbar, "Toolchain setup", (_, _) => ToolchainSetup());
        Add(toolbar, "Save source as", (_, _) => SaveSource());
        Add(toolbar, "Compile with luac", async (_, _) => await CompileAsync());
        Add(toolbar, "Select luac", (_, _) => SelectCompiler());
        toolbar.Controls.Add(compilerPath);
        Add(toolbar, "Check compiler", async (_, _) => await CheckCompilerAsync());

        var tabs = new TabControl { Dock = DockStyle.Fill };
        var sourceTab = new TabPage("Gateway Lua source");
        sourceTab.Controls.Add(source);
        tabs.TabPages.Add(sourceTab);

        var cryptoTab = new TabPage("Gateway string calculator");
        var calculator = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 5, ColumnCount = 1 };
        calculator.RowStyles.Add(new RowStyle(SizeType.Absolute, 53));
        calculator.RowStyles.Add(new RowStyle(SizeType.Percent, 32));
        calculator.RowStyles.Add(new RowStyle(SizeType.Absolute, 41));
        calculator.RowStyles.Add(new RowStyle(SizeType.Percent, 32));
        calculator.RowStyles.Add(new RowStyle(SizeType.Percent, 36));
        var cryptoBar = new FlowLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(5) };
        cryptoBar.Controls.Add(new Label
        {
            Text = "Crypto profile:",
            AutoSize = true,
            Padding = new Padding(3, 7, 0,
            0)
        });
        cryptoBar.Controls.Add(profile);
        cryptoBar.Controls.Add(new Label
        {
            Text = "Only use edited ciphertext after validating against your original file.",
            AutoSize = true,
            Padding = new Padding(8, 7, 0, 0)
        });
        calculator.Controls.Add(cryptoBar, 0, 0);
        calculator.Controls.Add(Wrap("Encrypted Lua literal or hexadecimal bytes", input), 0, 1);
        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(3) };
        Add(actions, "Decrypt →", (_, _) => Decrypt());
        Add(actions, "← Encrypt text", (_, _) => Encrypt());
        Add(actions, "Verify encrypted round trip", (_, _) => Verify());
        Add(actions, "Copy result", (_, _) => { if (result.TextLength > 0) Clipboard.SetText(result.Text); });
        calculator.Controls.Add(actions, 0, 2);
        calculator.Controls.Add(Wrap("Readable text to encrypt (or decrypted output)", plain), 0, 3);
        calculator.Controls.Add(Wrap("Result / diagnostics", result), 0, 4);
        cryptoTab.Controls.Add(calculator);
        tabs.TabPages.Add(cryptoTab);

        var logTab = new TabPage("Compiler / validation log");
        logTab.Controls.Add(output);
        tabs.TabPages.Add(logTab);
        fileLabel.Text = "No file opened. All edits export to new files; installed game assets are never modified.";
        Controls.Add(tabs);
        Controls.Add(fileLabel);
        Controls.Add(toolbar);
        tabs.SelectedIndex = 0;
        compilerPath.Text = FindCompiler() ?? "";
        output.Text = "Research-only. DI3 string codec was ported from an earlier research script.\r\n"
            + "The DI2 profile is not validated. The game may require a specific Lua 5.1 bytecode layout.\r\n"
            + "Compile only source text, never a .lua file containing compiled Lua bytecode.\r\n";
    }

    private static Control Wrap(string title, Control control)
    {
        var panel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(4) };
        var label = new Label { Dock = DockStyle.Top, Text = title, Height = 22 };
        panel.Controls.Add(control);
        panel.Controls.Add(label);
        return panel;
    }
    private static void Add(Control toolbar, string title, EventHandler handler)
    {
        var button = new Button { Text = title, AutoSize = true, Height = 29, Margin = new Padding(3) };
        button.Click += handler;
        toolbar.Controls.Add(button);
    }
    private void SetBusy(bool value)
    {
        busy = value;
        UseWaitCursor = value;
    }
    private static bool IsBytecode(byte[] bytes) => bytes.Length > 12
        && bytes[0] == 0x1B && bytes[1] == (byte)'L'
        && bytes[2] == (byte)'u' && bytes[3] == (byte)'a';

    private void OpenLua()
    {
        using var dialog = new OpenFileDialog { Filter = "Lua files|*.lua;*.luac|All files|*.*" };
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;
        try
        {
            byte[] bytes = File.ReadAllBytes(dialog.FileName);
            if (bytes.Length > LuaDecoder.MaximumBytes)
                throw new InvalidDataException("Lua limit: 16 MiB.");
            openedPath = dialog.FileName;
            originalBytecode = IsBytecode(bytes) ? bytes : null;
            source.Clear();
            if (originalBytecode == null)
            {
                source.Text = new UTF8Encoding(false, true).GetString(bytes);
                fileLabel.Text = $"Source: {dialog.FileName}";
            }
            else
            {
                fileLabel.Text = $"Lua 5.1 bytecode: {dialog.FileName} — decompile before editing";
                output.AppendText($"\r\nLoaded compiled chunk: {bytes.Length:N0} bytes, header {Convert.ToHexString(bytes.AsSpan(0, 12))}.\r\n");
                if (bytes[4] != 0x51)
                    output.AppendText("WARNING: Not Lua 5.1 bytecode.\r\n");
            }
        }
        catch (Exception e) { Error(e); }
    }

    private async Task DecompileAsync()
    {
        if (busy)
            return;
        if (originalBytecode == null)
        {
            MessageBox.Show(this, "Open a compiled Lua 5.1 file first.");
            return;
        }
        string? jar = FindDecompiler();
        if (jar == null)
        {
            using var dialog = new OpenFileDialog
            {
                Filter = "unluac JAR|*.jar|All files|*.*",
                Title =
                "Select unluac.jar (or run Toolchain setup)"
            };
            if (dialog.ShowDialog(this) != DialogResult.OK)
                return;
            jar = dialog.FileName;
        }
        SetBusy(true);
        try
        {
            source.Text = await ExternalLuaDecompiler.RunAsync(originalBytecode, jar);
            output.AppendText("\r\nDecompilation returned source. Review control flow and binary string literals before recompiling.\r\n");
            fileLabel.Text = $"Decompiled in memory: {openedPath} — original unchanged";
        }
        catch (Exception e) { Error(e); }
        finally { SetBusy(false); }
    }

    private void SaveSource()
    {
        if (source.TextLength == 0)
        {
            MessageBox.Show(this, "No source text to save.");
            return;
        }
        using var dialog = new SaveFileDialog
        {
            Filter = "Lua source|*.lua|Text|*.txt",
            FileName = "gateway_edited.lua",
            OverwritePrompt = true
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;
        if (openedPath != null && Path.GetFullPath(dialog.FileName).Equals(Path.GetFullPath(openedPath),
            StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show(this, "Export to a new filename to preserve the original.", "Read-only original");
            return;
        }
        try
        {
            File.WriteAllText(dialog.FileName, source.Text, new UTF8Encoding(false));
            output.AppendText("\r\nSaved source: " + dialog.FileName);
        }
        catch (Exception e) { Error(e); }
    }

    private void SelectCompiler()
    {
        using var dialog = new OpenFileDialog
        {
            Filter = "Windows Lua compiler|*.exe|All files|*.*",
            Title =
            "Select luac5.1.exe"
        };
        if (dialog.ShowDialog(this) == DialogResult.OK)
            compilerPath.Text = dialog.FileName;
    }

    private static string? FindDecompiler()
    {
        foreach (string name in new[] { "unluac.jar", "unluac-1.3.0.jar" })
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Tools", name);
            if (File.Exists(path))
                return path;
        }
        return null;
    }

    private void ToolchainSetup()
    {
        string folder = Path.Combine(AppContext.BaseDirectory, "Tools");
        string instructions = $"Integrated toolchain folder:\r\n{folder}\r\n\r\n"
            + "Build tools from your unluac-1.3.0.zip and lua-5.1.tar.gz using tools\\Build-GatewayToolchain.ps1 in the DIPlaybox source repository. "
            + "The script compiles unluac.jar using javac and luac5.1.exe using an x86 Visual Studio Developer Command Prompt.\r\n\r\n"
            + "DIPlaybox automatically discovers both outputs in Tools after rebuilding or copying them beside DIPlaybox.exe. "
            + "Java is still needed to run unluac.jar. There is no dependency on the original archive at runtime.";
        MessageBox.Show(this, instructions, "Gateway toolchain setup");
    }

    private static string? FindCompiler()
    {
        foreach (string name in new[] { "luac5.1.exe", "luac51.exe", "luac.exe" })
        {
            string local = Path.Combine(AppContext.BaseDirectory, "Tools", name);
            if (File.Exists(local))
                return local;
        }
        return null;
    }

    private static async Task<(int ExitCode, string Log)> RunCompiler(string exe, params string[] args)
    {
        if (!File.Exists(exe))
            throw new FileNotFoundException("Select the luac5.1.exe from the LuaBinaries ZIP.", exe);
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var arg in args)
            psi.ArgumentList.Add(arg);
        using var proc = Process.Start(psi) ?? throw new IOException("Could not start Lua compiler.");
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            var stdout = proc.StandardOutput.ReadToEndAsync(cts.Token);
            var stderr = proc.StandardError.ReadToEndAsync(cts.Token);
            await Task.WhenAll(stdout, stderr, proc.WaitForExitAsync(cts.Token));
            return (proc.ExitCode, (await stdout) + (await stderr));
        }
        catch
        {
            if (!proc.HasExited)
                proc.Kill(entireProcessTree: true);
            throw;
        }
    }

    private async Task CheckCompilerAsync()
    {
        if (busy)
            return;
        SetBusy(true);
        try
        {
            var (exit, log) = await RunCompiler(compilerPath.Text, "-v");
            output.AppendText($"\r\nCompiler check (exit {exit}):\r\n{log}\r\n");
            if (!log.Contains("Lua 5.1", StringComparison.OrdinalIgnoreCase))
                output.AppendText("WARNING: Expected a Lua 5.1 compiler.\r\n");
        }
        catch (Exception e) { Error(e); }
        finally { SetBusy(false); }
    }

    private async Task CompileAsync()
    {
        if (busy || source.TextLength == 0)
        {
            MessageBox.Show(this, "Decompile or enter Lua source before compiling.");
            return;
        }
        using var dialog = new SaveFileDialog
        {
            Filter = "Compiled Lua|*.lua;*.luac|All files|*.*",
            FileName = "gateway_compiled.lua",
            OverwritePrompt = true
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;
        if (openedPath != null && Path.GetFullPath(dialog.FileName).Equals(Path.GetFullPath(openedPath),
            StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show(this, "Choose a new output filename to protect the original.");
            return;
        }
        SetBusy(true);
        string temporary = Path.Combine(Path.GetTempPath(), "DIPlaybox-Gateway-" + Guid.NewGuid().ToString("N") +
            ".lua");
        try
        {
            await File.WriteAllTextAsync(temporary, source.Text, new UTF8Encoding(false));
            var (exit, log) = await RunCompiler(compilerPath.Text, "-o", dialog.FileName, temporary);
            output.AppendText($"\r\nluac exit={exit}\r\n{log}\r\n");
            if (exit != 0)
                throw new InvalidDataException("Lua compilation failed. See compiler log.");
            byte[] compiled = await File.ReadAllBytesAsync(dialog.FileName);
            if (!IsBytecode(compiled) || compiled[4] != 0x51)
                throw new InvalidDataException("Compiler did not produce Lua 5.1 bytecode.");
            output.AppendText($"Compiled {compiled.Length:N0} bytes. Header: {Convert.ToHexString(compiled.AsSpan(0, 12))}.\r\n");
            if (originalBytecode != null)
            {
                bool matches = compiled.AsSpan(0, 12).SequenceEqual(originalBytecode.AsSpan(0, 12));
                output.AppendText(matches
                    ? "Lua bytecode header matches original. This does NOT establish game compatibility.\r\n"
                    : $"WARNING: Header mismatch. Original: {Convert.ToHexString(originalBytecode.AsSpan(0, 12))}. Do not install without fixing compiler format.\r\n");
            }
            MessageBox.Show(
                this,
                "Compiled to:\r\n" + dialog.FileName +
                    "\r\n\r\nCheck the validation log. In-game compatibility is unverified.",
                "Gateway compile"
            );
        }
        catch (Exception e) { Error(e); }
        finally
        {
            try
            {
                File.Delete(temporary);
            }
            catch (IOException) { }
            SetBusy(false);
        }
    }

    private void RequireProfile()
    {
        if (profile.SelectedIndex != 0)
            throw new NotSupportedException("The DI2 encryption profile has not been established.");
    }
    private void Decrypt()
    {
        try
        {
            RequireProfile();
            byte[] encrypted = GatewayStringCodec.ParseCiphertext(input.Text);
            plain.Text = GatewayStringCodec.Describe(GatewayStringCodec.Decrypt(encrypted));
            result.Text =
                $"Ciphertext: {encrypted.Length} bytes. Round trip: {(GatewayStringCodec.VerifyRoundTrip(encrypted) ? "MATCH" : "MISMATCH")}";
        }
        catch (Exception e) { result.Text = "Decode failed: " + e.Message; }
    }
    private void Encrypt()
    {
        try
        {
            RequireProfile();
            byte[] encrypted = GatewayStringCodec.EncryptString(plain.Text);
            result.Text = GatewayStringCodec.ToLuaLiteral(encrypted) + Environment.NewLine
                + "Hex: " + Convert.ToHexString(encrypted);
        }
        catch (Exception e) { result.Text = "Encode failed: " + e.Message; }
    }
    private void Verify()
    {
        try
        {
            RequireProfile();
            byte[] encrypted = GatewayStringCodec.ParseCiphertext(input.Text);
            result.Text =
                GatewayStringCodec.VerifyRoundTrip(encrypted) ? "Round trip matches." : "Round trip mismatch.";
        }
        catch (Exception e) { result.Text = "Verification failed: " + e.Message; }
    }
    private void Error(Exception e)
    {
        output.AppendText("\r\nERROR: " + e + "\r\n");
        MessageBox.Show(this, e.Message, "DI Playbox Gateway Editor", MessageBoxButtons.OK, MessageBoxIcon.Error);
    }
}
