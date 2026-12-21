# Gateway Editor (experimental)

The **Gateway Editor** button in **Files Toolbox** opens a non-destructive Windows Forms research workbench. This is a first-stage implementation, **not** a confirmed Disney Infinity 2.0 or 3.0 Gateway round-trip editor.

## Localization Browser — read-only first stage

The Gateway character browser now has a **Find localization key** button.
Select a character such as Captain America (`IGP_CaptainAmerica`), click
**Find localization key**, choose the installed Disney Infinity 2.0 game
directory or its `assets` folder, and click **Search**.

This scans both loose candidate resource files and entries inside normal
ZIP / supported DI archives, looking for the exact key as UTF-8/ASCII,
UTF-16LE and UTF-16BE. Each hit includes its source path, ZIP member,
encoding, byte offset, and a small preview. Results can be exported as
CSV for audit. The scan is **read-only**, cancellable and bounded (small
files only, 100,000 relevant candidate files, 3,000 matches).

**Important:** A string hit is not necessarily the localization *definition*:
it may be a script reference. The scanner does not yet interpret or write
Disney Infinity 2.0's locale file format. Do not edit or replace resources
until we verify which file contains the actual translated text and how it is
encoded/loaded. This stage is intentionally discovery, not an unsupported
localization file writer.

Smoke tests are included in `Tests/GatewayNative` for loose text files
and ZIP member searching. Windows builds and real-game searches have not
yet been run here.

## DI2 Gateway decoder and character browser (new)

The provided DI2 `gateway.lua` was analyzed against the provided decompiled
`gateway (new one).lua` and `gateway_readable.txt`. The observed string cipher is:

- AES-128-CBC with key bytes `00 01 02 ... 0F`.
- PKCS#7 padding and one-byte typed plaintext tags: `1` = double,
  `2` = string, `3` = boolean.
- **Record-dependent IV**: ASCII `0123456789012345` XOR a 4-byte
  little-endian record counter repeated four times across the 16-byte IV.
- The counter changes by Gateway data record, not per string.

The C# decoder scans candidate record values 0–255 and accepts a value only
when exactly one candidate passes strict padding, tag, and type checks.
Unknown/ambiguous strings stay unresolved and are not decrypted or edited.

Independent checks against the supplied original `gateway.lua` (103,048 bytes,
3,161 string constants) found **3,087 uniquely decoded strings** using this
conservative rule; 74 constants remain unresolved, including the plaintext
`_G` string. These counts are research/probe results, **not yet a passing
Windows C# build test**.

Use **Gateway Editor → Edit compiled constants (native)**, then **Browse DI2
characters**. The character browser now **follows actual Lua 5.1 instructions** (`LOADK`,
`NEWTABLE`, and `SETTABLE`) and associates encrypted field keys with
their values within the same allocated table. It does **not** merely group
adjacent constants or IV runs. For safety it rejects unsupported control-flow
opcodes rather than guessing. It does not execute Lua. Choose an entry to select its displayName's compiled string
constant. The displayed `displayName` is often a **localization key**, not
the text rendered to players.

To edit a confidently decoded DI2 string, change the readable text, click
**Encrypt readable text**, then **Replace selected constant** and **Export
patched bytecode**. Output must have a different filename from the original;
the original remains unchanged. The editor preserves the original record-IV
counter, and rejects arbitrary ciphertext when in DI2 mode. It does not
recalculate other game-level checksums or guarantee the edited localization
key exists.

A valid encryption round trip **does not prove the game will load modified
Gateway content**. Make game backups and validate offline before installation.

## New: no-external-tools bytecode string editing

Click **Gateway Editor → Edit compiled constants (native)**. This native C# path reads Lua 5.1 compiled bytecode and shows every string constant, including binary encrypted values. Select a constant, edit its raw hexadecimal bytes, then click **Replace selected constant** and **Export patched bytecode**. For research with the DI3 profile, **Decrypt selected bytes** and **Encrypt readable text** are available. DI2 string encryption now uses the observed per-record IV rule; unresolved values remain protected.

This method edits the string constants in the **compiled bytecode directly** and rewrites the length fields. Lua instructions, untouched constants, header, and any four-byte zero trailer remain unchanged. It therefore does **not** require luac.exe, unluac.jar, or Java, and works even when those tools are missing. It **does not** offer general-purpose source compilation or decompilation, and edits of non-string Lua operations still require the external tools until they are ported.

Automated smoke tests are checked into `Tests/GatewayNative`:

    dotnet run --project Tests/GatewayNative/GatewayNative.csproj
    dotnet run --project Tests/GatewayNative/GatewayNative.csproj -- "C:\path\to\gateway.lua"

The second command runs non-destructive parsing and byte-for-byte no-op reproduction on your compiled file, plus verifies that three character records have matching IDs and names. This environment does not have the .NET SDK, so the C# smoke tests have **not** been executed. A separate format-level Python probe confirmed that the supplied DI2 gateway.lua contains 3,161 Lua string constants and four trailing zero bytes; that is why the editor explicitly preserves the trailer.

## Available now

- Open .lua/.luac as either UTF-8 Lua source or compiled Lua 5.1 bytecode.
- Decompile compiled Lua using a trusted, user-selected unluac.jar (requires Java installed).
- Save edited Lua **to a new source file**.
- Compile source to a new Lua 5.1 bytecode file using a user-selected luac5.1.exe.
- Compare the compiled Lua 5.1 header against the original bytecode header. A header match is **necessary but not sufficient** for game compatibility.
- Experimental **DI3** Gateway ciphertext calculator: decrypt strings, encrypt text to binary-safe Lua string literals, and check AES ciphertext round-trip. This ports the earlier di3_gateway.py research algorithm (AES-128-CBC, fixed key/IV, PKCS7, one-byte type tags).
- DI2 Gateway decrypt/re-encrypt is available for uniquely decoded typed strings; the DI3 fixed-IV codec is a separate experimental profile.
- Original files and installed game assets are never modified by the editor.

## Bundled toolchain from supplied sources

The first-stage implementation uses locally bundled tools instead of asking the user to select them every time. I verified unluac 1.3.0 can decompile the supplied compiled DI2 `gateway.lua` on a research machine, and that unluac can round-trip a small Lua 5.1 sample through source and recompilation. This does not establish binary equivalence for the game.

To reproduce from source, run `tools/Build-GatewayToolchain.ps1` with `-UnluacZip`, `-LuaTarGz`, and (optionally) `-LuaBinariesZip`; use a JDK and VS x86 compiler if building the Windows luac from C sources. The resulting `DIPlaybox/Tools` folder is copied alongside the app on build and publish. A Java runtime is still required for unluac; the decompiler is not yet ported to .NET.

## How to use your LuaBinaries ZIP

From your lua-5.1.5_Win32_bin.zip archive, extract **the whole package** to a local folder. It contains luac5.1.exe and Lua/Visual C++ runtime support files. Do not separate the EXE from required DLLs.

1. Launch DIPlaybox, then choose **Files Toolbox → Gateway Editor**.
2. Click **Select luac**, select the extracted luac5.1.exe, then **Check compiler**. It must report Lua 5.1.
3. Click **Open Lua**, choose the original compiled gateway.lua.
4. Click **Decompile (unluac)** and choose an unluac.jar, if you have one.
5. Review the recovered source; keep all binary strings intact, then edit or replace ciphertext using the verified correct profile.
6. Click **Save source as** to export a standalone editable file, or **Compile with luac** to create a new compiled Lua file.
7. Check **Compiler / validation log**. If the bytecode header differs, **do not install the output**.
8. Before deploying any game asset, separately verify decoded registry fields, semantic content, game archive packaging, and load behavior. Back up your game files.

## Not yet implemented / verified

- Complete DI2 Gateway mapping for unsupported Lua control-flow functions and the remaining undecoded constants; the supplied DI2 file uses only supported table-building opcodes.
- Full runtime-accurate character table browser, structured property editing, cloning and SKU allocation. A conservative decoded-name browser is available now.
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


## December 2026: opcode-based parser correction

The original grouping-by-IV prototype produced incorrect blank fields for most
character rows. The new `GatewayDi2Registry.Extract(bytecode, decoded)` explicitly
reconstructs each Lua table from bytecode instructions. A separate
**independent Python static-instruction probe** against the uploaded 103,048-byte
`gateway.lua` confirmed:

| Property | Result |
| --- | --- |
| Lua constants | 3,161 |
| Allocated tables | 304 |
| Tables with a character `name` | 90 |
| Named character tables with `id` | 90 |
| Named character tables with `displayName` | 90 |
| `TRN_Clu` | ID `1000152`, SKU `3`, displayName `IGP_Clu` |
| `FRO_Elsa` | ID `1000025`, displayName `IGP_Elsa` |
| `BHS_Baymax_MarkOne` | ID `1000148`, displayName `IGP_Baymax` |

These observations are from a separate Python validation of the opcode
algorithm, **not** proof that the new C# implementation compiles or runs.
Native C# smoke assertions have been added to
`Tests/GatewayNative/Program.cs` for these known records. Run them on Windows
before attempting edits. This fix is still in a draft pull request.


## Large game installations and scan limits

The initial Localization Browser stopped after visiting 12,000 **total files**,
including unrelated models and textures. This was too restrictive for a full
Disney Infinity installation. The updated scanner counts only files that could
contain localization keys (recognized loose-resource extensions and ZIPs),
with a 100,000-candidate safety cap. It ignores unrelated files for the cap
and continues to search ZIP members. Scan cancellation, per-entry size limits,
and the 3,000-match limit remain in place. To narrow scanning, choose the game's
`assets` directory or a specific `lang` folder if one exists.
