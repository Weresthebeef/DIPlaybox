# Gateway Editor (experimental)

The **Gateway Editor** button in DIPlaybox opens a non-destructive Windows Forms research workbench. This is a first-stage implementation, **not** a confirmed Disney Infinity 2.0 or 3.0 Gateway round-trip editor.

## New: no-external-tools bytecode string editing

Click **Gateway Editor → Edit compiled constants (native)**. This native C# path reads Lua 5.1 compiled bytecode and shows every string constant, including binary encrypted values. Select a constant, edit its raw hexadecimal bytes, then click **Replace selected constant** and **Export patched bytecode**. For research with the DI3 profile, **Decrypt selected bytes** and **Encrypt readable text** are available. DI2 string encryption remains **unverified** and is disabled.

This method edits the string constants in the **compiled bytecode directly** and rewrites the length fields. Lua instructions, untouched constants, header, and any four-byte zero trailer remain unchanged. It therefore does **not** require luac.exe, unluac.jar, or Java, and works even when those tools are missing. It **does not** offer general-purpose source compilation or decompilation, and edits of non-string Lua operations still require the external tools until they are ported.

Automated smoke tests are checked into `Tests/GatewayNative`:

    dotnet run --project Tests/GatewayNative/GatewayNative.csproj
    dotnet run --project Tests/GatewayNative/GatewayNative.csproj -- "C:\path\to\gateway.lua"

The second command runs non-destructive parsing and byte-for-byte no-op reproduction on your compiled file. This environment does not have the .NET SDK, so the C# smoke tests have **not** been executed. A separate format-level Python probe confirmed that the supplied DI2 gateway.lua contains 3,161 Lua string constants and four trailing zero bytes; that is why the editor explicitly preserves the trailer.

## Available now

- Open .lua/.luac as either UTF-8 Lua source or compiled Lua 5.1 bytecode.
- Decompile compiled Lua using a trusted, user-selected unluac.jar (requires Java installed).
- Save edited Lua **to a new source file**.
- Compile source to a new Lua 5.1 bytecode file using a user-selected luac5.1.exe.
- Compare the compiled Lua 5.1 header against the original bytecode header. A header match is **necessary but not sufficient** for game compatibility.
- Experimental **DI3** Gateway ciphertext calculator: decrypt strings, encrypt text to binary-safe Lua string literals, and check AES ciphertext round-trip. This ports the earlier di3_gateway.py research algorithm (AES-128-CBC, fixed key/IV, PKCS7, one-byte type tags).
- The **DI2** encryption profile is explicitly disabled pending testing. **Do not** assume the DI3 codec is valid for DI2 files.
- Original files and installed game assets are never modified by the editor.

## Bundled toolchain from supplied sources

The first-stage implementation uses locally bundled tools instead of asking the user to select them every time. I verified unluac 1.3.0 can decompile the supplied compiled DI2 `gateway.lua` on a research machine, and that unluac can round-trip a small Lua 5.1 sample through source and recompilation. This does not establish binary equivalence for the game.

To reproduce from source, run `tools/Build-GatewayToolchain.ps1` with `-UnluacZip`, `-LuaTarGz`, and (optionally) `-LuaBinariesZip`; use a JDK and VS x86 compiler if building the Windows luac from C sources. The resulting `DIPlaybox/Tools` folder is copied alongside the app on build and publish. A Java runtime is still required for unluac; the decompiler is not yet ported to .NET.

## How to use your LuaBinaries ZIP

From your lua-5.1.5_Win32_bin.zip archive, extract **the whole package** to a local folder. It contains luac5.1.exe and Lua/Visual C++ runtime support files. Do not separate the EXE from required DLLs.

1. Launch DIPlaybox, then click **Gateway Editor**.
2. Click **Select luac**, select the extracted luac5.1.exe, then **Check compiler**. It must report Lua 5.1.
3. Click **Open Lua**, choose the original compiled gateway.lua.
4. Click **Decompile (unluac)** and choose an unluac.jar, if you have one.
5. Review the recovered source; keep all binary strings intact, then edit or replace ciphertext using the verified correct profile.
6. Click **Save source as** to export a standalone editable file, or **Compile with luac** to create a new compiled Lua file.
7. Check **Compiler / validation log**. If the bytecode header differs, **do not install the output**.
8. Before deploying any game asset, separately verify decoded registry fields, semantic content, game archive packaging, and load behavior. Back up your game files.

## Not yet implemented / verified

- DI2 Gateway encryption/decryption and plaintext character-name mapping.
- Automatic character browsing, property editing, cloning, SKU allocation.
- Patching inside Disney Infinity encrypted archives.
- Lua bytecode semantic equivalence (the compiler currently compares only 12-byte headers).
- Real in-game compatibility tests on Windows. Compiler and WinForms runtime tests have **not** been run in this environment.

## Build

On Windows with the .NET 8 SDK, run:

    dotnet build DIPlaybox/DIPlaybox.csproj -c Release
    dotnet run --project DIPlaybox/DIPlaybox.csproj -c Release

For a portable self-contained Windows app:

    dotnet publish DIPlaybox/DIPlaybox.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o publish

**Important:** Recompilation alone does not prove that game files are safely re-encrypted or compatible. A valid Lua 5.1 chunk can still differ in semantics or required asset packaging.
