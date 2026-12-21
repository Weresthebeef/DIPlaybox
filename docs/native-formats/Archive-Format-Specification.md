# Archive format specification — PK-FFFF and ZIP32

Scope is native archive inspection and editing in DIPlaybox. This specification distinguishes the pinned DisneyInfinityTools research from local specimen validation. It applies to reviewed Windows PC Gold Edition archives and two Wii U console-alternate specimens.

## Signatures and profiles

| Profile | Raw leading bytes | Decoded leading bytes | Local evidence |
|---|---|---|---|
| Standard ZIP | 50 4B 03 04 | As stored | DI1 and DI2 PC, synthetic ZIP |
| Standard DI AES | 14 97 63 EA | 50 4B FF FF | DI3 PC language archive |
| PC alternate AES | BD 83 74 C0 | 50 4B FF FF | DI3 PC alternate choreography archive |
| Console alternate AES | 11 81 FD 42 | 50 4B FF FF | Two original Wii U archives |
| Plain indexed | 50 4B FF FF | Index signature | Recognized only; member profile unresolved |

Empty standard ZIPs may start with EOCD. ZIP64 and multi-volume writing are outside this implementation.

The three AES magic values were independently calculated in Phase B by encrypting a zero counter with each profile key and XORing the first four bytes with the indexed signature. The console alternate key was recovered from a PS3 runtime through RPCS3 and validated against two Wii U archives; the archive names do not demonstrate universal PlayStation or console compatibility.

## Annotated indexed archive layout

All indexed ZIP32 container fields are little-endian. The AES-128 CTR counter itself is incremented in big-endian order from zero.

| Offset / region | Field |
|---|---|
| 0x00 | Four decoded bytes 50 4B FF FF |
| 0x04 | u32 member count |
| 0x08 onward | Count × 8 bytes of index entries |
| after index | Local member records and packed payloads, possibly with padding |
| EOCD central offset | Central directory records |
| last 22 bytes, reviewed encrypted profile | End-of-central-directory record |

Index entries consist of a u32 MurmurHash3 x86-32 filename hash (seed 0) and u32 absolute local-record offset. The writer sorts entries by unsigned hash. Filename hashing uses original filename bytes; the observed DI PC format uses Latin-1. Newly named DI members must be representable in Latin-1. Do not derive a profile from a filename or extension.

Synthetic decoded index example for one member named foo, first member at offset 0x10. The independent known MurmurHash3 vector for foo is 0xF6A5C420.

```text
00000000  50 4B FF FF 01 00 00 00
00000008  20 C4 A5 F6 10 00 00 00
```

The example is artificial. It illustrates the index only and is not a complete archive.

## Local member header

| Relative offset | Length | Field |
|---|---:|---|
| 0x00 | 4 | PK 03 04 |
| 0x04 | 2 | ZIP version needed |
| 0x06 | 2 | Flags |
| 0x08 | 2 | Compression method (0 stored, 8 raw Deflate) |
| 0x0A | 4 | DOS time and date |
| 0x0E | 4 | CRC32, decoded payload |
| 0x12 | 4 | Packed size |
| 0x16 | 4 | Uncompressed size |
| 0x1A | 2 | Filename byte count |
| 0x1C | 2 | Local extra byte count |
| 0x1E | variable | Filename followed by extra fields |
| 30 + name length + extra length | packed size | Payload |

For indexed AES archives the index starts a CTR stream at zero, and each local record starts an independent stream at zero. The entire local header/name/extras is encrypted. Packed payload encryption continues from that byte offset in the local stream, including non-block-aligned offsets. Ordinary packed members encrypt min(512, packed size) bytes. DCT extension matches case-insensitively and encrypts the entire packed payload. Remaining ordinary packed bytes stay unchanged.

Decrypt first; then copy stored bytes or inflate Deflate bytes; verify the declared uncompressed size and CRC32. The dedicated editor exports raw local header/name/extras plus original packed bytes, and extraction exports the staged decoded bytes.

## Central directory

| Relative offset | Size | Field |
|---|---:|---|
| 0x00 | 4 | PK 01 02 |
| 0x04 / 0x06 | 2 each | Version made by / needed |
| 0x08 / 0x0A | 2 each | Flags / method |
| 0x0C | 4 | DOS time and date |
| 0x10 / 0x14 / 0x18 | 4 each | CRC32 / packed size / uncompressed size |
| 0x1C / 0x1E / 0x20 | 2 each | Name / extra / comment lengths |
| 0x22 / 0x24 / 0x26 | 2 / 2 / 4 | Disk / internal attributes / external attributes |
| 0x2A | 4 | Local-record absolute offset |
| 0x2E | variable | Name, extras, comment |

Known MD5 extra is identifier bytes 4B 46, length 13 00 (0x13 bytes), ASCII MD5 followed by a 16-byte digest of the decoded member. A synthetic extra starts:

```text
4B 46 13 00 4D 44 35 [16 synthetic digest bytes]
```

The reader compares recognized MD5 values to decoded member data in addition to CRC32. Other extras are shown as uninterpreted data and retained. ZIP64 and Unicode-path extra renaming require separate validation.

## End of central directory (EOCD)

| Relative offset | Size | Field |
|---|---:|---|
| 0x00 | 4 | PK 05 06 |
| 0x04 / 0x06 | 2 each | Disk / directory disk |
| 0x08 / 0x0A | 2 each | Counts on disk / total |
| 0x0C | 4 | Central directory byte size |
| 0x10 | 4 | Central directory absolute offset |
| 0x14 | 2 | Comment length / reviewed indexed zero tail |

Ordinary ZIP32 records are unencrypted. Reviewed encrypted DI archives share the directory and EOCD keystream in EOCD-first order: EOCD uses stream position zero, then the central directory uses byte offset 22, despite appearing earlier in the file. Validate central sizes, record counts, local header offsets, raw filename hashes and member bounds before writing.

## Rebuilding and preservation

The writer copies unchanged local-record ranges including packed data, updates only their central offsets, retains directory order and rebuilds a sorted hash index. It preserves existing metadata and unknown extras where possible. Renaming reuses the original packed stream and re-encrypts against the new header prefix; replacement data preserves method and recalculates size, CRC32 and recognized MD5. New DI members receive the known MD5 extra. New timestamps use measured DI conventions; original timestamps remain unchanged.

Upstream di3arc.py reports level-9 Deflate with a particular zlib memory-level configuration for exact authored streams. .NET DeflateStream SmallestSize is used for edited streams; its memLevel cannot be selected here, so changed compressed bytes are not claimed to match shipped output. Unchanged saves are direct byte-identical copies. Tests verify unchanged local records and central metadata except required offset changes on edited outputs.

The staged writer is available for ordinary ZIP32 and the three specifically tested AES profiles after validation. It does not authorize other platform layouts. Unknown extra semantics, self-extracting and split archives, ZIP64, unvalidated plaintext indexed members and unsupported methods or flag combinations require additional research.

## Safe editing tutorial

1. Open the archive in Archive Manager and select Native Archive Editor.
2. Inspect the detected profile, file tree, offsets, CRC and MD5. Select a field to view highlighted raw bytes and its decoded field value. Enter an absolute decimal or 0x hexadecimal offset to navigate raw data.
3. Select Validate and inspect the report. Export validation JSON if needed.
4. Extract a member or open its registered native editor. Supported OCT, MER and FSB5 edit forms return a staged replacement. Other registered formats open existing viewers or the format inspector until their dedicated editors exist.
5. Stage replacement, addition, deletion or rename; compare original and staged payloads; use Undo, Redo or Cancel all.
6. Save As to a separate archive path. The original is never the destination. The source is validated, a temporary archive is constructed and independently reopened for post-save validation, then moved into place. An existing destination is atomically replaced with its prior data retained as a uniquely named backup.
7. Test the generated archive in the intended game through an appropriate mod/override workflow. Valid archive structure does not certify modified asset behavior.

## Sources and attribution

- DisneyInfinityTools, Kokonotcu / Rüzgar Koray Genç, MIT, commit 772fc9f5380596bd32820fd613c54bc310b2c1ab. [FORMATS.md archive section](https://github.com/Kokonotcu/DisneyInfinityTools/blob/772fc9f5380596bd32820fd613c54bc310b2c1ab/FORMATS.md#2-archives-zip) and [di3arc.py](https://github.com/Kokonotcu/DisneyInfinityTools/blob/772fc9f5380596bd32820fd613c54bc310b2c1ab/di3arc.py).
- DI3Archives.cs original author unresolved, Luigi Auriemma / QuickBMS and DI BMS contributors, DI-Texture-Works and local RPCS3 key-recovery contributors. Preserve the existing notices and the included upstream MIT license.
- Local tests use six original archives and synthetic ZIPs. Phase-C1-Test-Results.json records the measured outcomes. No original assets are included.
