# DI Playbox patch notes

The versions before 1.1.0 are retrospective milestones based on project history. They do not establish publication dates or release tags.

## 1.2.0 | 13 Dec 2026 | CommaBeef table editor
- Open CommaBeef from Files Toolbox, double-click a CSV, TSV or PSV archive entry, or launch Playbox with a delimited file path.
- Filter across all columns or one column, click a heading to sort and edit cells directly. Add or delete rows and columns with undo and redo.
- Paste a cell range with Ctrl+V or use Ctrl+H to replace text in the filtered rows. Confirm the matching cell count before applying changes.
- Save writes all records in file order. Export View writes the filtered results in display order. Archive entries always save to a separate file.

## 1.1.0 | 13 Dec 2026 | Archive sorting and About
- Click a column heading to sort the archive. Click again to reverse the order. The arrow marks the active direction.
- Use File Type to group entries by extension. Size and Packed compare byte counts. Name restores the folder hierarchy.
- Sorting runs in the background and keeps selected entries together with their original data, even when filenames repeat.
- Open About to browse patch notes or copy the installed version for a bug report. Windows file properties now show the same version.

## 1.0.3 | 13 Dec 2026 | Audio conversion
- Identify extracted audio by its header, including files with hashed names. Choose a stream when a bank contains multiple clips.
- Convert supported Wwise Vorbis streams and v8 dialogue banks between byte orders. Export individual clips as WAV, PCM WEM or single-sample FSB5.
- Save numbered copies in Output/Audio. PCM exports omit event links and loop points. Test compatibility before replacing game assets.

## 1.0.2 | 13 Dec 2026 | Meridian editor
- Open a loose MER file or select an archive entry in Files Toolbox. Search the graph by node type, name or field.
- Edit locator names and choose existing SoundDialog cues in supported graphs. Save a new copy with a reopen check.
- Preserve the known 0x27 spawn anchor layout as read-only. Unrecognized layouts stop the edit.

## 1.0.1 | 12 Dec 2026 | Large archives
- Open and index archives in the background with progress and cancellation controls.
- Group files by folder and keep subfolders beside their parents. Filter the list without creating a row control for every entry.

## 1.0.0 | Dec 2026 | Files Toolbox
- Browse tools for characters, Gateway data, localization and asset previews from Files Toolbox.
- Open supported OCT scenes, inspect their record trees and edit supported numeric values in a separate copy.

## 0.4.0 | 1 Dec 2026 | Gateway and localization
- Inspect Lua 5.1 bytecode and edit string constants. Preserve the four-byte trailer present in DI 2.0 Gateway files.
- Search loose files and archives for localization keys. The scan limit counts relevant candidates so unrelated files no longer exhaust it.
- Report registry parsing errors in the Gateway browser without closing Playbox.

## 0.3.0 | Nov 2026 | Character mod builder
- Configure native PC characters, portraits, preload paths and audio dependencies.
- Validate a project and export a character mod ZIP for CrabeLoader.

## 0.2.0 | 6 Nov 2026 | Resource viewers
- Inspect Lua, BENT and MTB resources. Preview supported textures and meshes.

## 0.1.0 | 5 Nov 2026 | Archive prototype
- Browse ZIP and Disney Infinity archives, inspect entry sizes and extract files.

