# Builds dist\Nokori.exe and dist\NokoriReset.exe (single files, run on PCs without .NET installed)
# -Small builds small files in dist\small instead. They need the .NET 10 Desktop Runtime, and do not unpack DLLs to the temp folder
# Usage: build.ps1 [Nokori|Nokori.Reset] [-Small]
param([string[]]$Project = @('Nokori', 'Nokori.Reset'), [switch]$Small)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
if ($Small) { $out = 'dist\small'; $options = @('--self-contained', 'false') }
else { $out = 'dist'; $options = @('--self-contained', 'true', '-p:IncludeNativeLibrariesForSelfExtract=true', '-p:EnableCompressionInSingleFile=true') }
foreach ($p in $Project) {
  dotnet publish (Join-Path $PSScriptRoot $p) -c Release -r win-x64 @options -p:PublishSingleFile=true -p:DebugType=none -o (Join-Path $root $out)
  if ($LASTEXITCODE) { exit $LASTEXITCODE }
}
