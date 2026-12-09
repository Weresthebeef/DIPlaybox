# Run from a VS x86 Native Tools PowerShell with JDK available.
# powershell -File tools/Build-GatewayToolchain.ps1 -UnluacZip <zip> -LuaTarGz <tar.gz>
param(
 [Parameter(Mandatory=$true)][string]$UnluacZip,
 [Parameter(Mandatory=$true)][string]$LuaTarGz,
 [string]$LuaBinariesZip
)
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$destination = Join-Path $repo 'DIPlaybox/Tools'
$work = Join-Path $env:TEMP ('DIPlaybox-build-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force $work,$destination | Out-Null
function Run([string]$exe, [string[]]$parameters) {
 & $exe @parameters
 if ($LASTEXITCODE -ne 0) { throw "$exe failed with $LASTEXITCODE" }
}
try {
 Expand-Archive -LiteralPath (Resolve-Path $UnluacZip).Path -DestinationPath $work -Force
 $base = Join-Path $work 'unluac-1.3.0'
 if (!(Test-Path (Join-Path $base 'src/unluac/Main.java'))) { throw 'unluac source is missing' }
 $classes = Join-Path $work 'classes'
 New-Item -ItemType Directory -Force $classes | Out-Null
 Run 'javac' @('--release','8','-d',$classes,'-sourcepath',(Join-Path $base 'src'),(Join-Path $base 'src/unluac/Main.java'))
 $jar = Join-Path $destination 'unluac.jar'
 Run 'jar' @('cfm',$jar,(Join-Path $base 'MANIFEST.MF'),'-C',$classes,'.')
 Copy-Item (Join-Path $base 'license.txt') (Join-Path $destination 'unluac-LICENSE.txt') -Force
 Run 'java' @('-jar',$jar,'--version')

 Run 'tar' @('-xzf',(Resolve-Path $LuaTarGz).Path,'-C',$work)
 $src = Join-Path $work 'lua-5.1/src'
 if (!(Test-Path (Join-Path $src 'luac.c'))) { throw 'Lua 5.1 source not found' }
 if ($LuaBinariesZip) {
   $binaryWork = Join-Path $work 'prebuilt'
   Expand-Archive -LiteralPath (Resolve-Path $LuaBinariesZip).Path -DestinationPath $binaryWork
   $bin = Get-ChildItem $binaryWork -Recurse -File | Where-Object {$_.Name -in @('luac5.1.exe','luac51.exe','luac.exe')} | Select-Object -First 1
   if (!$bin) { throw 'LuaBinaries ZIP has no Lua 5.1 compiler' }
   Copy-Item $bin.FullName (Join-Path $destination 'luac5.1.exe') -Force
   # LuaBinaries Win32 uses side-by-side VC80 runtime and manifest files.
   # Retain package structure so the compiler starts on a clean Windows install.
   Get-ChildItem $bin.DirectoryName -File | Where-Object { $_.Extension -in @('.dll','.manifest') } | ForEach-Object {
      Copy-Item $_.FullName (Join-Path $destination $_.Name) -Force
   }
   $vc80 = Join-Path $bin.DirectoryName 'Microsoft.VC80.CRT'
   if (Test-Path $vc80) {
      Copy-Item $vc80 (Join-Path $destination 'Microsoft.VC80.CRT') -Recurse -Force
   }
 } else {
   if (!(Get-Command cl.exe -ErrorAction SilentlyContinue)) {throw 'Run in Visual Studio x86 Native Tools prompt or provide -LuaBinariesZip'}
   $build = Join-Path $work 'luac-build'
   New-Item -ItemType Directory $build | Out-Null
   Copy-Item (Join-Path $src '*') $build -Recurse
   Push-Location $build
   try {
     $sources = @(Get-ChildItem -Filter '*.c' | Where-Object {$_.Name -notin @('lua.c','luac.c','print.c')} | ForEach-Object Name)
     foreach ($file in $sources) { Run 'cl.exe' @('/nologo','/O2','/W3','/c',$file) }
     $objects = @($sources | ForEach-Object { [IO.Path]::ChangeExtension($_,'.obj') })
     Run 'lib.exe' (@('/nologo','/OUT:lua51-static.lib') + $objects)
     Run 'cl.exe' @('/nologo','/O2','/W3','/c','luac.c','print.c')
     Run 'link.exe' @('/nologo','/OUT:luac5.1.exe','luac.obj','print.obj','lua51-static.lib')
     Copy-Item 'luac5.1.exe' (Join-Path $destination 'luac5.1.exe') -Force
   } finally { Pop-Location }
 }
 Copy-Item (Join-Path $work 'lua-5.1/COPYRIGHT') (Join-Path $destination 'Lua-5.1-COPYRIGHT.txt') -Force
 Run (Join-Path $destination 'luac5.1.exe') @('-v')
 Write-Host "Toolchain built: $destination"
} finally {
 if (Test-Path $work) {Remove-Item -LiteralPath $work -Recurse -Force}
}
