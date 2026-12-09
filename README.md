# DI Playbox

DI Playbox is a Windows desktop tool for browsing Disney Infinity archives, inspecting game resources, building native PC character mods for CrabeLoader, and researching Gateway data. It uses .NET 8, with a Windows Forms interface and WPF previews. Unity and QuickBMS are optional tools outside this workflow.

## Build and run

Install the .NET 8 SDK for Windows. From the repository root, run:

~~~powershell
dotnet build DIPlaybox/DIPlaybox.csproj -c Release
dotnet run --project DIPlaybox/DIPlaybox.csproj -c Release
~~~

Pass a file path after `--` to open it at startup. To publish a self-contained Windows x64 build:

~~~powershell
dotnet publish DIPlaybox/DIPlaybox.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o publish
~~~

Launch `publish\DIPlaybox.exe`. Keep any optional toolchain files included in the publish folder alongside the app.

## Browse and extract archives

1. Click **Open** or drag an archive onto the window. DI Playbox shows filenames, unpacked and packed sizes, and compression methods.
2. Filter by filename and select entries. Use **Extract Selected** or **Extract All** and choose an output folder.
3. Use **Test** to check whether entries can be read, including size and CRC checks for supported Disney Infinity entries.
4. Use **New ZIP**, **Add Files**, or **Delete Selected** to edit an ordinary ZIP.

The archive browser opens standard ZIPs and supported encrypted Disney Infinity `PK-FFFF` archives. Encrypted DI archives are read-only in the browser. The character builder can rewrite supported members in exported archive copies as part of its own workflow.

## Inspect loose files or archive members

Open a loose resource with the corresponding **Open** button, or double-click a supported entry in an open archive.

| Resource | What you can do |
| --- | --- |
| Lua, LUAC, DNAX, SX | View highlighted source and inspect supported Lua 5.1 bytecode or literal tables. Optional external decompilation uses unluac and Java. See [Lua viewer](DIPlaybox/LUA_VIEWER.md). |
| BENT and MTB | Search read-only trees for supported records, sections, materials, and sampler bindings. Inspect offsets and hex. See [BENT and MTB viewers](DIPlaybox/BENT_MTB_VIEWERS.md). |
| TBODY, TSTREAM, DDS, PNG | Preview supported PC and Wii U texture formats and export a PNG copy. |
| Model OCT | Orbit and zoom supported PC and Wii U models in bind pose, with available textures and a skeleton overlay. Use **Texture assets folder** to point lookup at a game, assets, or extracted texture folder. See [texture and model previews](DIPlaybox/TEXTURE_MODEL_VIEWERS.md). |

## Build a character mod

1. Open **Character mod builder** and select your installed PC game folder. You can also point it at an extracted assets folder.
2. Choose the Luigi or Chick Hicks preset, or enter the native actor, DNA, model, and progression references. Review the preload includes and files.
3. Choose a portrait resource or supply a custom image. Use **Preview portrait** to check it before export. Set the existing audio bank, dialogue ID, and any **Audio dependencies**.
4. Save and validate the project, then click **Export mod ZIP**.
5. Close the game and use **Install exported ZIP** with the same installation and mods configuration. This applies startup audio dependencies listed in the installation plan. Restart, enter a Toy Box, and look for the character's entry in CrabeLoader's **F5** menu.

The builder targets existing native PC character assets and supported Lua 5.1 table layouts. The Cars presets use shared McQueen audio as an experimental starting point. Exported archive copies are specific to the source installation. Re-export if the source archives change. To undo an install, use **Restore backup** and select its `installation.json` under the game's `.di-playbox-backups` folder.

## Work with Gateway and localization

- **Inspect compiled Gateway data.** Open **Gateway Editor**, load a compiled `gateway.lua`, and choose **Edit compiled constants (native)**. In DI2 mode, use **Browse DI2 characters** to inspect character records and select a display-name constant. Supported edits can be exported to a new bytecode file without external Lua tools.
- **Work with Lua source.** The Gateway Editor can open and save source, decompile with unluac and Java, and compile with a Lua 5.1 compiler. The DI3 ciphertext tools are experimental. A bytecode header match or encryption round trip does not establish in-game compatibility.
- **Find localization references.** Open **Localization Browser**, or choose **Find localization key** from a DI2 character record. Select the game or assets folder, enter a key such as `IGP_CaptainAmerica`, and click **Search**. Results from loose files and supported archives can be exported as CSV. A match may be a reference to the key. The browser searches without editing localization files.

See the [Gateway Editor guide](DIPlaybox/GATEWAY_EDITOR.md) for the native editing workflow, external tool setup, and current compatibility limits.

## Compatibility and issue reports

- Supported DI entry compression is stored or deflate. Alternate-key `psx_` and special `.dct` variants may fail. Password-protected standard ZIPs are unsupported.
- Extraction limits are 512 MiB per entry and 4 GiB total. Standard ZIP creation adds individual files.
- Model previews show static geometry. Animation, cloth, and game shader effects are outside the preview scope.
- For an issue report, include the tool revision, game version and platform, file type, operation, and complete error message. Share diagnostic details or a synthetic sample where possible.

DI Playbox is an unofficial project. See [LICENSE](LICENSE) for the repository license. Disney Infinity and its assets belong to their respective rights holders.
