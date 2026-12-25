# Builds dist\Nokori.exe and dist\NokoriReset.exe (single files, run on PCs without .NET installed)
# Usage: build.ps1 [Nokori|Nokori.Reset]
param([string[]]$Project = @('Nokori', 'Nokori.Reset'))
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
foreach ($p in $Project) {
  dotnet publish (Join-Path $PSScriptRoot $p) -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -o (Join-Path $root 'dist')
  if ($LASTEXITCODE) { exit $LASTEXITCODE }
}
