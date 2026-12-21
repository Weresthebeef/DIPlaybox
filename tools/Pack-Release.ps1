# Package the existing Release build. No build or running app is modified.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$repo = Split-Path -Parent $PSScriptRoot
$project = Join-Path $repo 'DIPlaybox'
$bin = Join-Path $project 'bin'
$builds = @(Get-ChildItem -LiteralPath (Join-Path $bin 'Release') -Directory -Filter 'net*-windows*' |
    Where-Object { Test-Path -LiteralPath (Join-Path $_.FullName 'DIPlaybox.exe') -PathType Leaf })
if ($builds.Count -ne 1) { throw 'Expected exactly one Windows Release build containing DIPlaybox.exe.' }
$root = $builds[0].FullName
$exe = Get-Item -LiteralPath (Join-Path $root 'DIPlaybox.exe')
$version = ($exe.VersionInfo.ProductVersion -split '\+')[0]
if ($version -notmatch '^\d+\.\d+\.\d+(\.\d+)?(-[a-zA-Z0-9.-]+)?$') { throw 'Invalid executable product version.' }
$files = [ordered]@{}
foreach ($name in 'DIPlaybox.exe','DIPlaybox.dll','DIPlaybox.deps.json','DIPlaybox.runtimeconfig.json','DIPlaybox.Preview.dll') {
    if (!(Test-Path -LiteralPath (Join-Path $root $name) -PathType Leaf)) { throw "Missing $name" }
}
# Include runtime components, but keep user data, debug symbols and earlier packages out.
foreach ($file in Get-ChildItem -LiteralPath $root -File) {
    if ($file.Name -match '\.(exe|dll|deps\.json|runtimeconfig\.json|manifest)$' -or $file.Name -eq 'README.txt') {
        $files[$file.Name] = $file.FullName
    }
}
foreach ($dir in 'Tools','runtimes') {
    $path = Join-Path $root $dir
    if (!(Test-Path -LiteralPath $path -PathType Container)) { continue }
    foreach ($file in Get-ChildItem -LiteralPath $path -Recurse -File) {
        if ($file.Extension -in '.zip','.pdb','.log','.bak','.tmp') { continue }
        $name = $file.FullName.Substring($root.Length+1).Replace('\','/')
        $files[$name] = $file.FullName
    }
}
foreach ($name in 'Tools/vgmstream/vgmstream-cli.exe','Tools/vgmstream/COPYING','Tools/lua5.1.exe','Tools/luac5.1.exe','Tools/unluac.jar') {
    if (!$files.Contains($name)) { throw "Missing bundled tool or notice $name" }
}
$files['LICENSE'] = Join-Path $repo 'LICENSE'
$files['README.md'] = Join-Path $repo 'README.md'
$files['README.txt'] = Join-Path $repo 'README.txt'
# Preserve the relative documentation links in the repository README.
foreach ($guide in 'AUDIO_CONVERTER.md','BENT_MTB_VIEWERS.md','GATEWAY_EDITOR.md','LUA_VIEWER.md','TEXTURE_MODEL_VIEWERS.md') {
    $files["DIPlaybox/$guide"] = Join-Path $project $guide
}
$notes = Join-Path $project 'CHANGELOG.md'
if (Test-Path -LiteralPath $notes) {
    $first = Select-String -LiteralPath $notes -Pattern '^## (\S+) ' | Select-Object -First 1
    if ($first -and $first.Matches[0].Groups[1].Value -eq $version) { $files['CHANGELOG.md'] = $notes }
    else { Write-Warning 'Skipping changelog because the version differs from the executable.' }
}
$dest = Join-Path $bin 'Releases'
[void][IO.Directory]::CreateDirectory($dest)
$stem = "DIPlaybox-v$version"
$target = Join-Path $dest "$stem.zip"
for ($i=2; Test-Path -LiteralPath $target; $i++) { $target = Join-Path $dest "$stem-$i.zip" }
$temp = Join-Path $dest ([guid]::NewGuid().ToString()+'.tmp')
Write-Host "Packing $stem from $root"
try {
    $zip = [IO.Compression.ZipFile]::Open($temp,'Create')
    try {
        foreach ($entry in $files.GetEnumerator()) {
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,$entry.Value,$entry.Key,'Optimal')
        }
    } finally { $zip.Dispose() }
    $zip = [IO.Compression.ZipFile]::OpenRead($temp)
    try {
        if ($zip.Entries.Count -ne $files.Count) { throw 'Package file count mismatch.' }
        foreach ($entry in $zip.Entries) {
            $sha = [System.Security.Cryptography.SHA256]::Create()
            try {
                $stream = $entry.Open()
                try { $hash = [Convert]::ToBase64String($sha.ComputeHash($stream)) }
                finally { $stream.Dispose() }
                $original = [IO.File]::OpenRead($files[$entry.FullName])
                try { $expected = [Convert]::ToBase64String($sha.ComputeHash($original)) }
                finally { $original.Dispose() }
            } finally { $sha.Dispose() }
            if ($hash -cne $expected) {
                throw "Verification failed for $($entry.FullName)"
            }
        }
    } finally { $zip.Dispose() }
    [IO.File]::Move($temp,$target)
    Write-Host "Verified $($files.Count) files. Saved $target"
} finally {
    if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp }
}
