# Audio Converter
Open Files Toolbox → Audio Converter. Browse using All files for hashed PS4 assets. Select a stream and output format, then Encode / Save. Output/Audio is relative to the executable. Existing files receive numbered siblings. Only enable DI encryption for a destination that expects it. Hashed asset names and game registration remain separate steps.

The direct Vorbis path changes byte order for supported Wwise fmt chunks of length 66. It verifies a reverse conversion before writing. A whole DBNK conversion requires a compatible v8 bank and compatible clips. Raw embedded media can be exported from complete Wwise bank entries. Prefetch fragments require their full streams.

PCM exports use one mono or stereo stream, up to 256 MiB per file. A new FSB5 has one sample. It cannot replace a multi-sample bank without rebuilding its mappings. PCM conversions discard loops, cue metadata and event bindings. PC and PS4 Vorbis use the same byte order. ATRAC9 decoding is supported through vgmstream. No proprietary ATRAC9 or Wwise Vorbis encoding is performed. Verify memory, codec and bank requirements on each target before deployment.

Decoder location is Tools/vgmstream/vgmstream-cli.exe with runtime DLLs. See the accompanying COPYING and README.md for credits. Format references include [vgmstream FSB5](https://github.com/vgmstream/vgmstream/blob/master/src/meta/fsb5.c) and [Wwise](https://github.com/vgmstream/vgmstream/blob/master/src/meta/wwise.c). Check redistribution requirements separately before publishing binaries.
