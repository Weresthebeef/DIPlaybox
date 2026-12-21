# Universal Tuple Editor (Phase C.2)

The shared native tuple codec supports binary OCT, MER, MERDEBUG, BENT, BANM and BCT files. It detects the signature and byte order from the contents. The specific asset family is inferred from the extension. Unknown subtypes and malformed or unverified layouts are inspection-only.

## Usage

1. Open **Files Toolbox → Universal Tuple Editor** for a loose file, or choose **Edit Selected Tuple** for an archive selection.
2. Use the hierarchy, record list, name table and hexadecimal view to locate a field. Filter by name, pool or type.
3. Edit fixed-width integer, float or existing name-reference values and keys. Undo or redo changes as needed.
4. Save a validated new copy. In the Native Archive Editor, **Open Native Editor** opens the shared tuple editor and allows staging the edited member for archive repacking. **Specialized OCT / MER Editor** opens the existing editors with their semantic controls.

## Binary layout

| Offset | Field | Representation |
| --- | --- | --- |
| 0x00 | Magic | 0x45017629 (LE `29 76 01 45`, BE `45 01 76 29`) |
| 0x04 | Version | IEEE754 1.1, bits 0x3F8CCCCD |
| 0x08 | Reserved | u32, zero in supported revision |
| 0x0C | Name-table size | u32 bytes |
| 0x10 | Record-data size | u32 bytes |
| 0x14 | Record count | u32, zero sentinel accepted |
| 0x18–0x3B | Remaining header | Preserved verbatim |
| 0x3C | Name table | NUL-terminated strings, indexed by order |
| 0x3C + name size | Record stream | Endian-aware variable-length records |

Each record starts with a u16 flag (upper six bits hierarchy depth, lower ten bits type) and a u16 name index. The type uses bits 0–1 for node/list/scalar (1/2/3), bit 2 for an optional u16 key, bits 3–5 for name/float/integer/blob (1/2/3/4), bits 6–7 for count width minus one, and bits 8–9 for integer width minus one. Counts apply to lists and length-prefixed blobs. Name references are u16, floats are IEEE754 binary32, and integer widths span 1–4 bytes. A synthetic LE scalar integer record `1B 00 00 00 2A` has depth zero, type 0x01B, index zero and value 42.

Saving preserves all original widths, offsets and unedited bytes. Structural changes, name-table resizing, blob interpretation, four-byte count layouts and nonbinary BANM variants are excluded from writing. The UI permits a maximum of 4096 editable values per record and a 64 MiB file size. Game-specific semantics and in-game loading of modified content require further testing.

## Validation and attribution

377 checks passed across synthetic cases and 64 original binary tuples from DI1, DI2 and DI3 PC and two Wii U big-endian OCT files. Every recognized original round-tripped exactly. The upstream Python codec independently matched record counts and exact bytes for 62 LE specimens. The original assets were read without modification. Existing viewers, native archive editing and other regression suites passed.

Technical reference: [Kokonotcu, DisneyInfinityTools FORMATS.md](https://github.com/Kokonotcu/DisneyInfinityTools/blob/772fc9f5380596bd32820fd613c54bc310b2c1ab/FORMATS.md) and [oct.py](https://github.com/Kokonotcu/DisneyInfinityTools/blob/772fc9f5380596bd32820fd613c54bc310b2c1ab/oct.py), MIT license. DIPlaybox retains its existing specialized readers and uses a native C# codec without a Python runtime dependency.
