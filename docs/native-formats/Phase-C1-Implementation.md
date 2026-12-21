# Phase C.1 — Dedicated Native Archive Editor

DIPlaybox adds a dedicated Native Archive Editor to the existing Archive Manager. The main ZIP operations, Files Toolbox and preview paths remain available.

## Implementation

- NativeArchiveDocument composes ArchiveService with a bounded ZIP32 index, local-header, central-directory and EOCD parser. The reader exposes physical offsets, raw/decrypted records, hash index values, named extra fields and known MD5 values.
- NativeArchiveEditorForm provides a folder/file tree, internal path and extension filter, member list, original technical information, selectable field ranges and hex offset navigation. Validation and JSON export are available for original archives and saved copies.
- ArchiveEditSession uses immutable temporary replacement payload files and reversible entry snapshots. It supports replace, add, remove, rename, undo, redo, cancel and explicit index rebuild. Extract uses staged data, and raw-record export retains the original record bytes. Compare shows original/staged sizes, SHA-256 and first differing offset.
- Existing OCT, MER and supported FSB5 forms can stage rebuilt bytes directly into the archive session. Registry-selected viewable assets use existing previews; unsupported editors open the format inspector. Additional native DCT, CHD, texture and material writers remain future milestones.
- Save As rejects the original destination path, validates source and output, streams unchanged records and no-op copies, verifies changed payload bytes, and atomically publishes the temporary output. If the destination exists, its previous contents are saved to an adjacent unique backup.
- The dedicated copy writer preserves original packed bytes for unchanged and renamed members, preserves extra fields and comments where compatible, rebuilds offsets and the sorted name-hash index, and recalculates CRC32 and recognized MD5 on changed entries. The existing character-builder writer remains available.

## Profile gate

| Profile | Status |
|---|---|
| Standard ZIP | Validated for reviewed ZIP32 archives |
| Standard DI AES | Validated against a DI3 language archive, including DCT replacement |
| PC alternate AES | Validated against an original DI3 choreography archive |
| Console alternate AES | Validated against both original Wii U archive specimens |
| Plain indexed / unknown | Identification only, edits unavailable |

Alternate-profile writing was enabled in the delivered build after edited-copy tests on original specimens. No universal console or platform compatibility is implied. Structural errors, duplicate names, unsupported flags/methods and malformed directory/index records disable writes. The original files remain read-only.

## Testing

The release tests cover no-op byte identity, single/multiple replacement, stored/Deflate, add/remove/rename, index rebuilding, preserved compressed streams and central metadata, malformed inputs, duplicate names and corrupt MD5/hash rejection, a 128 MiB stored archive, DCT replacement, destination backup, unchanged originals and OCT/MER/FSB5 stage callbacks. Existing Phase B archive, registry, UI, Gateway, CommaBeef and character-builder checks are included. See Phase-C1-Test-Results.json. Release built with zero warnings and errors. 147 dedicated archive-editor checks, 205 Phase B archive checks and 401 registry checks passed. The native editor smoke test verified OCT, MER and FSB5 staged callback output and saved archive readback.

## Remaining limitations

- Only reviewed ZIP32 directory structures and Stored/Deflate compression are writable. Plain indexed profiles, ZIP64, split archives and unsupported flags require separate work. Completely malformed archive opening reports an error and permits export of the failed validation result.
- Unknown extra fields are preserved but not semantically decoded. Unknown name-dependent extras may require future specialized handling; Unicode path extra renaming is explicitly rejected. Modified Deflate streams are not guaranteed to reproduce the original compressor's memLevel.
- The hex view highlights selected record fields and supports raw absolute offset navigation; large payloads are bounded previews rather than a whole-file hex editing surface.
- Archive validation establishes structure, hashes and decoded payload consistency. In-game compatibility of a changed asset requires its own test.
- Added OCT models without an original companion context use the inspector; native model preview still depends on matching material/vertex/index companions.
- Save As commits a validated separate output and retains the staged session and undo history. Direct modification of the open original archive is intentionally unavailable. Other specialized format editors remain C.2 and later work.

The archive format specification documents layout, encryption, synthetic examples and attribution. NativeFormatRegistry.json contains updated capability metadata. The local Wiki pages and package are updated without publishing game data or private research.
