# DCT Localization Dictionary Editor

## Usage

Open **Files Toolbox → DCT Dictionary Editor** or select a DCT archive member and choose **Edit Selected DCT**. Double-clicking a recognized dictionary also opens the editor. Search by hash, resolved key name or translation. The editor automatically loads sibling `stringids*.dct` dictionaries from a loose directory or the current archive; **Load stringids** allows manual selection. Unresolved hashes remain visible as `#xxxxxxxx`.

Select an entry, edit its translation, then **Apply translation**. Navigating to a different entry or saving also applies pending edits. Undo, redo and discard operate on applied changes. **Save dictionary copy** creates a new file. In Native Archive Editor use **Open native editor**, **Stage archive replacement**, and save a new archive copy. The original archive stays read-only. The existing Localization Browser remains available.

## Binary format (little-endian)

| Offset | Size | Meaning |
| --- | --- | --- |
| 0x00 | 4 | ASCII DICT, hex `44 49 43 54` |
| 0x04 | 4 | Version `0x2000` |
| 0x08 | 4 | Hash seed |
| 0x0C | 4 | Relative pointer `0x13` to slot table |
| 0x10 | 4 | Slot count |
| 0x14 | 4 | Constant 1 |
| 0x18 | 4 | Relative pointer to container records / end of slot table |
| 0x1C | 4 | Container count, zero for supported variant |
| 0x20 | 12 × slots | Hash table |
| After table | Variable | UTF-8 NUL-terminated value pool |

Relative offsets use `field address + 1 + signed rel`. Each slot holds u32 hash, signed relative pointer to value, and u32 reserved zero. An unused slot contains twelve zero bytes. Keys are hashed using seeded Bob Jenkins lookup2 over Latin-1; an ellipsis is normalized to ampersand for the observed spelling exception. The initial slot is hash modulo slot count, followed by linear probing. A canonical pool starts with an empty string, then each distinct translation in first-use slot order. As a synthetic example, at slot address 0x2C a hash of one and pointer 0x14 to value 0x45 would be represented by `01 00 00 00 14 00 00 00 00 00 00 00`.

The writer preserves the seed, complete hash table size, placement, hashes and reserved fields. It rebuilds deduplicated UTF-8 strings and all relative value pointers. A dictionary must reconstruct exactly before editing is enabled; every output is parsed and checked against the intended values. Long and non-ASCII values are supported. NUL, invalid UTF-8, unreachable hashes, duplicate key hashes and out-of-bounds offsets are rejected. Noncanonical supported headers permit inspection only. Addition/removal of keys, reseeding, and optional container records require additional validation. The 31 DI1 lang.zip dictionaries have container count one and are excluded. File sizes are limited to 64 MiB and slots to one million.

## Local validation

945 of 976 original DCT members from 26 DI1/DI2/DI3 PC language archives matched exactly and accepted an edited translation on readback. The remaining 31 members from DI1 lang.zip use container records. No original archives were modified. The name resolver matched 6,713,890 entry occurrences, including repeated keys across languages. Both Win32- and Xbox 360-labelled files occur in these PC archive samples; physical console runtime behavior is untested. The original supported samples include a variety of hash seeds. Runtime loading of edited content remains unverified.

The implementation is native C#. Research reference: [DisneyInfinityTools FORMATS.md section 9](https://github.com/Kokonotcu/DisneyInfinityTools/blob/772fc9f5380596bd32820fd613c54bc310b2c1ab/FORMATS.md#9-localisation-dct), [dct.py](https://github.com/Kokonotcu/DisneyInfinityTools/blob/772fc9f5380596bd32820fd613c54bc310b2c1ab/dct.py), and [native DCT codec](https://github.com/Kokonotcu/DisneyInfinityTools/blob/772fc9f5380596bd32820fd613c54bc310b2c1ab/native/di1compat/formats/dct.hpp), Kokonotcu / Rüzgar Koray Genç, MIT. Existing DIPlaybox upstream license notice is retained.
