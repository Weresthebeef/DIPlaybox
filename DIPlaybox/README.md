# DI Playbox 1.2.0

DI Playbox is a Windows desktop toolkit for Disney Infinity archives, game resources, CrabeLoader character mods and research tables. It uses .NET 8, Windows Forms and WPF previews. You can use it without Unity or QuickBMS.

## Start here

Extract the **entire release ZIP** into a writable folder. Keep the DLLs and `Tools` beside `DIPlaybox.exe`. The packaged Release build requires the .NET 8 Desktop Runtime for Windows. Start `DIPlaybox.exe` and choose **Open Archive** or **Files Toolbox**. You can open the toolbox without loading a game archive.

Select **About** on the main toolbar to check the installed version, browse the embedded release history and copy the version or patch notes for issue reports. The earliest entries in the changelog are reconstructed milestones.

| Task | Where to start |
| --- | --- |
| Browse, sort, test or extract files | **Open Archive** or drop a ZIP onto the main window |
| Create an ordinary ZIP or change its contents | **New ZIP**, **Add Files**, **Delete Selected** |
| Filter a research table or edit a CSV | **Files Toolbox → Data Tables → CommaBeef** |
| Open a script or inspect bytecode | **Files Toolbox → Lua Viewer** |
| Edit translations in native DCT dictionaries | **Files Toolbox → DCT Dictionary Editor** or **Edit Selected DCT** |
| Edit Gateway constants or find a display name | **Gateway Editor** or **Localization Browser** in Files Toolbox |
| Inspect materials, textures, models and scenes | **Files Toolbox → Asset Viewers** |
| Edit a graph reference | **Meridian Editor (.mer)** or **Edit Selected MER** |
| Inspect or edit binary OCT, MER, MERDEBUG, BENT, BANM and BCT | **Files Toolbox → Universal Tuple Editor** or **Edit Selected Tuple** |
| Change a numeric scene value | **Experimental OCT Editor** or **Edit Selected OCT** |
| Identify or convert extracted audio | **Files Toolbox → Audio Converter** |
| Inspect a native character ZIP and launch asset editors | **Character Mod Builder → Open character ZIP** |
| Build, install or restore a character mod | **Files Toolbox → Character Mod Builder** |

Keep a backup of the original files. The archive browser treats encrypted game archives as read-only. Editors and exporters have their own save rules. Installing a character mod can change files in the game folder.

## Browse and extract archives

1. Click **Open Archive** or drag an archive onto the window. Opening and indexing run in the background. Follow the progress indicator or select **Cancel**. The initial list groups entries by folder hierarchy.
2. Click **Name**, **File Type**, **Size**, **Packed** or **Compression** to sort. Click again to reverse the direction. **Name** restores folder grouping. Sorting runs in the background and preserves the selected entries.
3. Filter by filename and select entries. Use **Extract Selected** or **Extract All** and choose an output folder.
4. Use **Test Archive** to check whether entries can be read, including size and CRC checks for supported Disney Infinity entries.
5. Use **New ZIP**, **Add Files**, or **Delete Selected** to edit an ordinary ZIP.

The archive browser opens standard ZIPs and supported encrypted Disney Infinity `PK-FFFF` archives. Encrypted DI archives are read-only in the browser. The character builder can rewrite supported members in exported archive copies as part of its own workflow.

## CommaBeef table editor

Open **Files Toolbox → Data Tables → CommaBeef**, then **Open**. You can also double-click a CSV, TSV or PSV archive entry, use **Edit in CommaBeef** for a selected entry, or pass a table path to the executable. Archive entries save to a separate file.

**Open as** defaults to delimiter detection from the first record. Choose comma, tab, semicolon or pipe before opening a file to override it. Clear **First row is header** for a headerless table. Record numbers in the margin refer to source order.

| Action | How it works |
| --- | --- |
| New / Open | **Ctrl+N** starts a blank table. **Ctrl+O** opens a file. |
| Filter and sort | **Ctrl+F** searches all columns or one selected column. Click a heading to sort, then click again to reverse. **Reset View** clears the filter and sort. |
| Edit and paste | Double-click or press **F2** to edit. Select a starting cell and press **Ctrl+V** to paste tab-separated data into an existing range of visible cells. |
| Replace | **Ctrl+H** matches text without regard to case in filtered rows and the selected search column, or all columns. Review the matching cell count before confirming. |
| Reshape | Add or delete rows and columns, or rename a header. Structural edits reset the view. Use **Undo** and **Redo** for recent changes in this document. |
| Save / Save As | **Ctrl+S** saves every record in file order. **Ctrl+Shift+S** chooses another filename and output delimiter. |
| Export View | Write the visible records in their current sort order, including the header if enabled. Use a different output file. |

For example, filter a localization export by a display key and choose **Export View** to send just the matches. **Save** would keep every row.

Cells remain text, including leading zeros, multiline values and formulas. CommaBeef does not evaluate formulas. Other spreadsheet programs may evaluate them when opening a CSV. Saving normalizes quoting and uses the first record separator throughout. Supported encodings are strict UTF-8 with or without a BOM and BOM-marked UTF-16. The editor works in memory with limits of 128 MiB, 1 million records, 1,024 columns and 5 million cells.

## Inspect loose files or archive members

Open **Files Toolbox** and choose the viewer for a loose file. For supported viewer formats in an archive, double-click a supported entry or select it before opening **Files Toolbox** and choose **View Selected Archive Entry**.

| Resource | What you can do |
| --- | --- |
| Lua, LUAC, DNAX, SX | View highlighted source and inspect supported Lua 5.1 bytecode or literal tables. Optional external decompilation uses unluac and Java. See [Lua viewer](LUA_VIEWER.md). |
| BENT and MTB | Search read-only trees for supported records, sections, materials, and sampler bindings. Inspect offsets and hex. See [BENT and MTB viewers](BENT_MTB_VIEWERS.md). |
| TBODY, TSTREAM, DDS, PNG | Preview supported PC and Wii U texture formats and export a PNG copy. |
| Model OCT | Orbit and zoom supported PC and Wii U models in bind pose, with available textures and a skeleton overlay. Use **Texture assets folder** to point lookup at a game, assets, or extracted texture folder. See [texture and model previews](TEXTURE_MODEL_VIEWERS.md). |

## Edit an OCT scene (experimental)

Open **Files Toolbox → Experimental OCT Editor** and use **Open OCT** for a loose file. For an archive member, select the OCT first and choose **Files Toolbox → Edit Selected OCT**. **What this editor does** opens the in-app guide.

The editor supports the reviewed little- and big-endian OCT scene layouts used by Disney Infinity 2.0 and 3.0. Select a record and use **Edit Numeric Value** for supported scalar fields and small float arrays. **Save OCT Copy** writes to a new filename. An untouched export is byte-identical. Text, raw buffers, record structure, and companion files remain read-only.

Test an unchanged export first, then repeat the test with one known field changed. Deploy the copy through the same loose override or archive workflow the game uses for that asset. In-game loading of the edited output is unverified.

## Edit Meridian graphs

For a loose file, choose **Files Toolbox → Meridian Editor (.mer) → Open MER**. For a graph inside an archive, select it first and choose **Files Toolbox → Edit Selected MER**. The input limit is 64 MiB.

1. Search by node type, name or field. Select a reference to see its details.
2. Edit a supported locator name or choose an existing SoundDialog cue from the graph. Select **Apply reference** to stage the change.
3. Choose **Save copy**. Playbox reopens the output to check the result. Test the copy in the intended game and scene.

The known `0x27` spawn anchor stays read-only. Unsupported layouts stop the edit. Changing a cue cannot supply missing audio, trigger a mission event or guarantee playback.

## Identify and convert audio

Extract the source first. Open **Files Toolbox → Audio Converter** and browse for the file. Choose **All files** for an asset with a hashed name. Playbox reads the header. Select a stream if the bank contains several, choose an available output and click **Encode / Save**.

- Output goes to `Output/Audio` beside the executable. A name collision creates a numbered copy.
- Supported Wwise Vorbis streams and compatible v8 dialogue banks can change byte order. Individual clips can export as WAV, PCM WEM or single-sample FSB5. Complete embedded media can be extracted from supported banks.
- Enable **Apply Disney Infinity file encryption** only if the destination requires it. Conversion does not register a bank or rebuild events, dependencies or game-specific filenames.
- PCM exports lose loop points and event bindings. They support one mono or stereo stream up to 256 MiB. The tool does not encode proprietary ATRAC9 or Wwise Vorbis. See the [Audio Converter guide](AUDIO_CONVERTER.md) for platform and codec limits.

## Work with Gateway and localization

Open **Files Toolbox** to launch **Gateway Editor** or **Localization Browser**.

- **Inspect compiled Gateway data.** Open **Gateway Editor**, load a compiled `gateway.lua`, and choose **Edit compiled constants (native)**. In DI2 mode, use **Browse DI2 characters** to inspect character records and select a display-name constant. Supported edits can be exported to a new bytecode file without external Lua tools.
- **Work with Lua source.** The Gateway Editor can open and save source, decompile with unluac and Java, and compile with a Lua 5.1 compiler. The DI3 ciphertext tools are experimental. A bytecode header match or encryption round trip does not establish in-game compatibility.
- **Find localization references.** Open **Localization Browser**, or choose **Find localization key** from a DI2 character record. Select the game or assets folder, enter a key such as `IGP_CaptainAmerica`, and click **Search**. Results from loose files and supported archives can be exported as CSV. A match may be a reference to the key. The browser searches without editing localization files.

See the [Gateway Editor guide](GATEWAY_EDITOR.md) for the native editing workflow, external tool setup, and current compatibility limits.

## Character mod builder

**Files Toolbox → Character Mod Builder** opens an editor for unlocking an
existing native PC character. Luigi and Chick Hicks presets are included.

1. Choose the installed game folder and, optionally, an extracted assets folder.
2. Select a preset or enter the exact actor name, native DNA/model paths and
   progression reference. Edit preload includes/files in their tabs.
3. Choose an existing portrait resource or a custom image; **Preview portrait**
   displays the selected art. Custom images are fitted into a 128×128 PC DDS.
4. Set an existing audio bank and dialogue ID. Add bank/dependency filenames in
   **Audio dependencies**. English `.dbnk` resources are checked.
5. Save the project, validate it, then **Export mod ZIP**.
6. Close the game and use **Install exported ZIP** in this editor. Choose the
   same installation/mod configuration used for export. Restart the game,
   enter a Toy Box, and select the character from its F5 menu entry.

The generated ZIP contains a normal CrabeLoader mod folder plus a DI Playbox
installation plan. Use DIPlaybox's installer when startup audio dependencies
are present: simply copying the mod folder does not apply those changes.
Archive copies preserve unrelated encrypted local records and are checked by
reading the changed members back. Sources are read-only during export.
The installer checks source/archive/audio hashes, stages the mod, and backs up
previous content under the game's `.di-playbox-backups` folder. **Restore backup**
accepts that installation's `installation.json` and checks for later changes
before restoring the previous mod and audio tables.

This feature edits supported literal-table PC Lua 5.1 character data without
executing it. Unsupported data layouts fail export. It does not convert models
or animations, invent missing voice lines, or establish in-game compatibility.
The two Cars presets use McQueen's shared audio bank as an experimental baseline
while retaining LU/CH dialogue IDs. Their gameplay/audio behavior remains subject
to in-game testing. Export packages include installation-specific archive copies;
re-export after other mods change those source archives.

## Build on Windows

1. Install the **.NET 8 SDK** (Windows).
2. Extract this project folder.
3. Open PowerShell inside the `DIPlaybox` folder.
4. Run:

```powershell
dotnet build -c Release
dotnet run -c Release -- "C:\path\to\archive.zip"
```

To publish a standalone Windows executable (win-x64):

```powershell
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o publish
```

The resulting application is `publish\DIPlaybox.exe`. The SDK is required to build; the self-contained published app does not require users to install the runtime.

## Limitations / cautions

- The Lua viewer update builds successfully and passed 24 decoder/highlighting/archive assertions. Full interactive UI coverage and the optional external unluac action still need manual testing.
- DI archive reads were checked against real data.zip and gamedb/core/core.zip samples; this does not certify all archive variants.
- The archive browser reads DI archives without modifying them. The character builder writes supported archive copies during export.
- DI entry compression methods 0 (stored) and 8 (deflate) only.
- The original QuickBMS script may have special cases for `.dct`, `psx_` archives, and other compression methods. These are **not implemented**.
- ZIP encryption/password-protected ZIPs are not supported by .NET ZipArchive.
- Individual entry safety limit: 512 MiB; total extraction safety limit: 4 GiB.
- Only adds top-level files to standard ZIPs in the archive browser; no folder import yet.
- DI local headers use the original implementation's reset-to-zero CTR behavior; some archive variants may require corrections.
- Before setting this as the system default `.zip` app, test it with ordinary and DI archives. Windows "Open with" -> "Choose another app" is the easiest safe first test. Keep your previous ZIP program available.

## Design

- `Core/ArchiveService.cs`: format detection, DI AES-CTR index, per-entry extraction, standard ZIP reading, safe extraction.
- `MainForm.cs`: desktop archive UI and normal ZIP editing.
- `Program.cs`: Windows application entry point.

Set the three-part Version in DIPlaybox.csproj and prepend a release section to [CHANGELOG.md](CHANGELOG.md) before building. The About screen reads the embedded notes.

## Make a versioned release ZIP

From the repository root after a Release build, run `DIPlaybox/bin/Pack-Release.cmd` or `tools/Pack-Release.cmd`. The packer uses Windows PowerShell, reads the version from the existing executable and writes a verified ZIP under `DIPlaybox/bin/Releases`. Repeated runs add a number to the filename. It does not rebuild the app or use the separate AudioConverter build directory.

Keep the optional Lua 5.1 tools, their runtime files, unluac and vgmstream in the Release build's `Tools` directory before packaging. The packer checks for required files. Java is needed for external unluac decompilation. The native constant editor works without it.

Run the standalone CommaBeef checks with `dotnet run --project CommaBeefTests/CommaBeefTests.csproj -c Release`. The default fixture is synthetic. To test a different build, keep the sample checks aligned with the expected columns and values.

### Native Format Inspector

Open **Files Toolbox → Native Format Inspector** to browse the supported format catalog and inspect any loose file. Select an archive member and choose **Inspect Selected Format** to inspect its decoded contents (up to 64 MiB). The inspector reads a bounded header, shows matching signatures, preliminary structural checks, byte order, game/platform candidates, companion files, the existing editor and writer restrictions, and the reference source. Extension-only results and ambiguous tuple subtypes are explicitly identified. Exact version and platform may require the full native parser and companion assets.

Automatic preview routing prefers recognized binary signatures. Existing extension-based routing continues for headerless or unresolved content. ZIP and archive mutation remain under Archive Manager and the existing editor workflows. The registry does not authorize new write operations. **Export registry JSON** produces the portable encyclopedia catalog.

The archive reader independently identifies standard ZIP and the standard DI, PC alternate and console alternate AES profiles. It validates member size and CRC32, and decrypts full packed DCT payloads. The dedicated Native Archive Editor supports staged copies of the validated alternate ZIP32 specimens; unsupported variants remain read-only. The plain indexed signature is recognized but its member profile remains unresolved.

To run the lightweight format registry tests, use:

~~~powershell
dotnet run --project Tests/NativeFormats/NativeFormats.csproj -c Release
~~~

Optional arguments after `--` are local asset filenames to probe without writing them.

## Universal Tuple Editor

Inspect the record hierarchy, name table and hex offsets, and edit fixed-width numeric or existing name references with undo/redo. Save a validated copy or stage a replacement through Native Archive Editor. Unknown layouts and text BANM remain outside binary writing. The specialized OCT and MER editors remain available.


## DCT Dictionary Editor

Search translation values, resolve names using sibling stringids dictionaries, edit values with undo/redo, and save a validated copy or stage archive replacements. Supports canonical DICT v0x2000 from DI1, DI2 and DI3. Optional container variants remain unsupported.


## Character Asset Workspace

Open Files Toolbox, Character Mod Builder, then Open character ZIP. Browse the role-based tree or search the inventory. Select a member and use the assigned editor button or double-click. Preview remains available for model, texture and Lua inspection. Supported native editors can stage replacements, undo/redo at archive level and save a verified archive copy. The Character DNA Editor edits uniquely identified literal string fields through the existing static compiler.

The character ZIP name is the root of the workspace. Associated resources automatically appear beneath that root when the game installation is detected, including matching shared DNA, progression/toolset scripts, sibling archives, exact MTB texture references and possible UI/audio companions. The combined inventory shows the actual source, and selecting a related file opens its assigned editor or source archive. For an archive outside the installation use Find related character files and choose the game folder. Add external resources links manually selected files or ZIPs, including custom sound banks. Save primary ZIP copy writes only the primary archive; external resources retain their own save-copy workflow. Filename candidates require review. The existing unlock-mod exporter remains available from the builder. Shared runtime resources and active mod overrides require further manual resolution.


