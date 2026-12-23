# Builds dist\Nokori.exe (single file, runs on PCs without .NET installed)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
dotnet publish (Join-Path $PSScriptRoot 'Nokori') -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -o (Join-Path $root 'dist')
exit $LASTEXITCODE
