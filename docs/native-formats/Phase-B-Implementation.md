# DIPlaybox Phase B — Native Format Infrastructure

**Scope:** native archive identification and reading, shared format metadata and validation infrastructure.  
**Baseline:** Phase A audit and DIPlaybox .NET 8 WinForms / Preview architecture.  
**Reference:** DisneyInfinityTools commit 772fc9f5380596bd32820fd613c54bc310b2c1ab (MIT).

## B.1 Archive encryption profiles

| Profile | Raw signature | Reader | Existing writer |
| --- | --- | --- | --- |
| Standard ZIP | 50 4B 03 04 | Yes | Existing ordinary ZIP workflow |
| Standard DI | 14 97 63 EA | Yes | Existing default-profile patch copy |
| PC alternate | BD 83 74 C0 | Yes | Disabled |
| Console alternate | 11 81 FD 42 | Yes | Disabled |
| Plain indexed | 50 4B FF FF | Identification only | Disabled |

All three AES signatures were independently derived from the supplied keys using AES-128 encryption of a zero counter and XOR against the four decoded signature bytes. ArchiveEncryption centralizes these profiles and the offset-aware AES-CTR transform. Detection uses the binary header, including extensionless and hashed names. ArchiveService reports its resolved encryption profile and the archive manager displays it in the status bar.

The console alternate key was recovered by local research from a PS3 runtime using RPCS3, then validated on two Wii U archives. Phase B revalidated both specimens and matched the 17 recorded member hashes. This establishes compatibility for those original specimens. Other console editions, revisions and outer content encryption remain unresolved.

## B.2 DCT payload correction

- The archive index uses its own CTR stream at zero.
- Each local member header starts another CTR stream at zero; encrypted payload bytes start at stream position 30 + filename length + extra length.
- Standard packed payloads decrypt up to 512 bytes. Case-insensitive DCT names decrypt the entire packed payload.
- Decryption precedes Stored/Deflate processing. The reader enforces declared size and CRC32, including ordinary ZIP entries. The checked index bounds and physical member span checks reject overlap and truncation.
- ArchiveService and the existing DiPackageWriter share the AES transform, DCT encrypted-length rule and CRC implementation.
- The existing default DI writer requires a separate destination; an unchanged copy is byte-identical. Alternate profile write support remains disabled.

Original asset tests read DI1 and DI2 standard ZIPs, a default-key DI3 language archive containing DCT members exceeding the encrypted 512-byte prefix, a DI3 PC alternate archive and the two Wii U specimens. Original SHA-256 hashes were compared before and after. The default-key writer was exercised only on disposable copies. The larger archive editing and directory-validation improvements belong to Phase C.

## B.3 Registry

NativeFormatRegistry contains 24 descriptors with format families, signatures, extension candidates, byte order, game/platform candidates, editor registrations, writer availability, validation status, companion dependencies, limitations, references and attribution. Archive profile detection shares the same implementation as ArchiveService. A magic match is preliminary and ambiguous record families remain ambiguous until inspected by a specialized codec.

The Native Format Inspector opens loose assets or selected archive entries. The catalog and selected format evidence are read-only. **Export registry JSON** creates the versioned machine-readable catalog with structured archive profile compatibility. The generated NativeFormatRegistry.json excludes local machine paths, original asset payloads and private research files.

## B.4 Validation

See Phase-B-Test-Results.json for actual results. The Release build passed with zero warnings/errors, 205 archive checks, 400 registry checks, and the existing UI, Gateway, CommaBeef and character-builder regression suites. The two original Wii U archives were also verified again under disposable extensionless hashed filenames. Automated regression coverage includes independent AES magic verification, extensionless hashed filenames, three AES profiles, unaligned encrypted local extras, Stored and Deflate, full DCT encryption, incorrect key mixtures, malformed/truncated index and member records, overlapping offsets, CRC corruption, ZIP and indexed extraction, local original asset CRC/size validation, recorded Wii U SHA-256 verification, byte-identical no-op output and default-profile DCT copy readback. The existing Gateway, CommaBeef, UI and character-builder tests were also retained.

Run the tests from the source root using .NET 8-compatible SDK tooling.

```powershell
dotnet build DIPlaybox/DIPlaybox.slnx -c Release
dotnet run --project Tests/ArchiveProfiles/ArchiveProfiles.csproj -c Release
dotnet run --project Tests/NativeFormats/NativeFormats.csproj -c Release
dotnet run --project Tests/BuilderTests.csproj -c Release -- --format-ui-smoke
dotnet run --project Tests/GatewayNative/GatewayNative.csproj -c Release
dotnet run --project CommaBeefTests/CommaBeefTests.csproj -c Release
```

ArchiveProfiles supports optional --local <manifest.json> and --json <result.json>. The local manifest describes each specimen's path, name, expected profile, optional recorded member hashes, requireDct and testWriter flags. The manifest and original assets remain local. NativeFormats supports --export <registry.json> and optional read-only sample paths.

## Unresolved format and platform differences

- Plain indexed PK-FFFF archives have a recognizable header; their member-profile combinations remain unresolved in DIPlaybox.
- PC alternate and console alternate archive writing remain unavailable. Further PS3, PS4, Xbox 360, Xbox One and Wii U revisions need original samples and explicit validation.
- Full central-directory/hash/MD5 cross-validation, arbitrary archive edits, ZIP64 and unsupported ZIP compression/data-layout variants remain future work. Exact rebuild of modified compressed streams is not claimed.
- Binary tuple signatures cannot uniquely specify OCT/MER/BENT/BANM/BCT semantics or platform. DI1/DI2/DI3 and console-specific record/layout variations need the common codec audit and per-variant tests.
- DCT extraction and decryption are resolved for the validated archive profile; native dictionary parsing/writing, CHD editing, structural Meridian editing, material/texture write-back, collision, shader, animation and save editors remain separate milestones.
- Existing FSB5 editing is restricted to supported PCM16/MPEG profiles. Other FMOD variants and console audio codecs remain pending.
- Game/platform candidates are based on reviewed reference corpora rather than universal claims from an asset suffix.

## Attribution and documentation

Credit the existing DI3Archives.cs lineage (original author unresolved), Luigi Auriemma / QuickBMS and the DI BMS contributors, DI-Texture-Works and the local RPCS3 key research contributors, and Kokonotcu / Rüzgar Koray Genç for DisneyInfinityTools native format research. The pinned reference is MIT and its full notice is preserved alongside this documentation. DIPlaybox retains its existing GPL-3.0 license and other notices. The Phase B C# changes use .NET cryptographic and compression libraries.

The local Wiki checkout and packaged Markdown pages have updated Archives and Extraction, File Format Index, Credits and References, and a new Native Format Registry page. Public posting is a separate action. No game assets, local specimen paths or private research materials are included in the encyclopedia catalog or Wiki pages.

[DisneyInfinityTools reference](https://github.com/Kokonotcu/DisneyInfinityTools/tree/772fc9f5380596bd32820fd613c54bc310b2c1ab)
