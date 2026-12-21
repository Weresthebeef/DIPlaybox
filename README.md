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

The archive browser opens standard ZIPs and the three validated encrypted Disney Infinity `PK-FFFF` profiles (standard DI, PC alternate and console alternate), identified from their binary signatures even when the filename is hashed. Stored and Deflate member reads verify uncompressed length and CRC32; DCT payloads are decrypted in full. Encrypted DI archives are read-only in the browser. The console alternate was recovered through RPCS3 and validated against two Wii U archives; broader console compatibility remains unverified. The character builder can rewrite supported members in exported archive copies as part of its own workflow.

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
| Lua, LUAC, DNAX, SX | View highlighted source and inspect supported Lua 5.1 bytecode or literal tables. Optional external decompilation uses unluac and Java. See [Lua viewer](DIPlaybox/LUA_VIEWER.md). |
| BENT and MTB | Search read-only trees for supported records, sections, materials, and sampler bindings. Inspect offsets and hex. See [BENT and MTB viewers](DIPlaybox/BENT_MTB_VIEWERS.md). |
| TBODY, TSTREAM, DDS, PNG | Preview supported PC and Wii U texture formats and export a PNG copy. |
| Model OCT | Orbit and zoom supported PC and Wii U models in bind pose, with available textures and a skeleton overlay. Use **Texture assets folder** to point lookup at a game, assets, or extracted texture folder. See [texture and model previews](DIPlaybox/TEXTURE_MODEL_VIEWERS.md). |

## Native Archive Editor

Open an archive in Archive Manager and click **Native Archive Editor**. The dedicated editor shows the folder/file tree, full member paths, original compression sizes, offsets, CRC32, MD5 extras, decoded index/directory fields and raw hexadecimal ranges.

Select a file to preview or open its registered native editor. OCT, MER and supported FSB5 editors can return their edited bytes as staged archive replacements. Use **Replace**, **Add**, **Remove**, **Rename**, **Rebuild index** (DI only), **Undo**, **Redo** and **Cancel all** to stage changes. **Compare original / staged** shows size, hashes and the first differing byte. Extracted files use staged contents; raw export retains the original local header and packed data.

Use **Validate** and **Export validation JSON** to inspect original archive integrity. **Save As** validates the source and rebuilt output and writes a separate copy. Existing destination files receive a uniquely named backup before atomic replacement. Alternate AES writing is available for the tested PC/Wii U ZIP32 structures, and unsupported profiles or structural issues disable edits. General native DCT/CHD/texture/material editors are future milestones.

See [Phase C.1 implementation](docs/native-formats/Phase-C1-Implementation.md) and [archive format specification](docs/native-formats/Archive-Format-Specification.md).
## Identify native assets

Open **Files Toolbox → Native Format Inspector**, or select a member in an archive and choose **Inspect Selected Format**. The read-only inspector detects recognized binary headers and shows format evidence, game/platform candidates, byte order, companion files, existing tool support and write restrictions. The format catalog includes currently unsupported editor candidates for future development. **Export registry JSON** writes the machine-readable format catalog with attribution and compatibility data.

Existing viewers use recognized signatures when available and extension hints for unresolved or headerless files. See the [native format registry guide](DIPlaybox/README.md#native-format-inspector) and [Phase B implementation and validation](docs/native-formats/Phase-B-Implementation.md).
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
- PCM exports lose loop points and event bindings. They support one mono or stereo stream up to 256 MiB. The tool does not encode proprietary ATRAC9 or Wwise Vorbis. See the [Audio Converter guide](DIPlaybox/AUDIO_CONVERTER.md) for platform and codec limits.

## Build a character mod

1. Open **Files Toolbox → Character Mod Builder** and select your installed PC game folder. You can also point it at an extracted assets folder.
2. Choose the Luigi or Chick Hicks preset, or enter the native actor, DNA, model, and progression references. Review the preload includes and files.
3. Choose a portrait resource or supply a custom image. Use **Preview portrait** to check it before export. Set the existing audio bank, dialogue ID, and any **Audio dependencies**.
4. Save and validate the project, then click **Export mod ZIP**.
5. Close the game and use **Install exported ZIP** with the same installation and mods configuration. This applies startup audio dependencies listed in the installation plan. Restart, enter a Toy Box, and look for the character's entry in CrabeLoader's **F5** menu.

The builder targets existing native PC character assets and supported Lua 5.1 table layouts. The Cars presets use shared McQueen audio as an experimental starting point. Exported archive copies are specific to the source installation. Re-export if the source archives change. To undo an install, use **Restore backup** and select its `installation.json` under the game's `.di-playbox-backups` folder.

## Work with Gateway and localization

Open **Files Toolbox** to launch **Gateway Editor** or **Localization Browser**.

- **Inspect compiled Gateway data.** Open **Gateway Editor**, load a compiled `gateway.lua`, and choose **Edit compiled constants (native)**. In DI2 mode, use **Browse DI2 characters** to inspect character records and select a display-name constant. Supported edits can be exported to a new bytecode file without external Lua tools.
- **Work with Lua source.** The Gateway Editor can open and save source, decompile with unluac and Java, and compile with a Lua 5.1 compiler. The DI3 ciphertext tools are experimental. A bytecode header match or encryption round trip does not establish in-game compatibility.
- **Find localization references.** Open **Localization Browser**, or choose **Find localization key** from a DI2 character record. Select the game or assets folder, enter a key such as `IGP_CaptainAmerica`, and click **Search**. Results from loose files and supported archives can be exported as CSV. A match may be a reference to the key. The browser searches without editing localization files.

See the [Gateway Editor guide](DIPlaybox/GATEWAY_EDITOR.md) for the native editing workflow, external tool setup, and current compatibility limits.

## Build and package from source

These commands use the source repository. Install the .NET 8 SDK for Windows and run them from the repository root.

~~~powershell
dotnet build DIPlaybox/DIPlaybox.csproj -c Release
dotnet run --project DIPlaybox/DIPlaybox.csproj -c Release
~~~

Pass a ZIP, CSV, TSV or PSV file path after `--` to open it at startup. To publish a self-contained Windows x64 build:

~~~powershell
dotnet publish DIPlaybox/DIPlaybox.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o publish
~~~

Launch `publish\DIPlaybox.exe`. Keep any optional toolchain files included in the publish folder alongside the app.

### Make a versioned release ZIP

After a Release build, run `DIPlaybox/bin/Pack-Release.cmd` or `tools/Pack-Release.cmd`. The packer uses Windows PowerShell, reads the version from the existing executable and writes a verified ZIP under `DIPlaybox/bin/Releases`. Repeated runs add a number to the filename. It does not rebuild the app or use the separate AudioConverter build directory.

Keep the optional Lua 5.1 tools, their runtime files, unluac and vgmstream in the Release build's `Tools` directory before packaging. The packer checks for required files. Java is needed for external unluac decompilation. The native constant editor works without it.

Run the standalone CommaBeef checks with `dotnet run --project CommaBeefTests/CommaBeefTests.csproj -c Release`. The default fixture is synthetic. To test a different build, keep the sample checks aligned with the expected columns and values.

## Compatibility and issue reports

- Supported DI entry compression is stored or deflate. Alternate-key `psx_` and special `.dct` variants may fail. Password-protected standard ZIPs are unsupported.
- Extraction limits are 512 MiB per entry and 4 GiB total. Standard ZIP creation adds individual files.
- Model previews show static geometry. Animation, cloth, and game shader effects are outside the preview scope.
- For an issue report, include the tool revision, game version and platform, file type, operation, and complete error message. Share diagnostic details or a synthetic sample where possible.

DI Playbox is an unofficial project. See [LICENSE](LICENSE) for the repository license. Disney Infinity and its assets belong to their respective rights holders.

## Universal Tuple Editor

Inspect the record hierarchy, name table and hex offsets, and edit fixed-width numeric or existing name references with undo/redo. Save a validated copy or stage a replacement through Native Archive Editor. Unknown layouts and text BANM remain outside binary writing. The specialized OCT and MER editors remain available.


## DCT Dictionary Editor

Search translation values, resolve names using sibling stringids dictionaries, edit values with undo/redo, and save a validated copy or stage archive replacements. Supports canonical DICT v0x2000 from DI1, DI2 and DI3. Optional container variants remain unsupported.


## Character Asset Workspace

Open Files Toolbox, Character Mod Builder, then Open character ZIP. Browse the role-based tree or search the inventory. Select a member and use the assigned editor button or double-click. Preview remains available for model, texture and Lua inspection. Supported native editors can stage replacements, undo/redo at archive level and save a verified archive copy. The Character DNA Editor edits uniquely identified literal string fields through the existing static compiler.

The character ZIP name is the root of the workspace. Associated resources automatically appear beneath that root when the game installation is detected, including matching shared DNA, progression/toolset scripts, sibling archives, exact MTB texture references and possible UI/audio companions. The combined inventory shows the actual source, and selecting a related file opens its assigned editor or source archive. For an archive outside the installation use Find related character files and choose the game folder. Add external resources links manually selected files or ZIPs, including custom sound banks. Save primary ZIP copy writes only the primary archive; external resources retain their own save-copy workflow. Filename candidates require review. The existing unlock-mod exporter remains available from the builder. Shared runtime resources and active mod overrides require further manual resolution.


