# Local test server (no install needed). Usage: powershell -ExecutionPolicy Bypass -File serve.ps1
param([int]$Port = 0, [switch]$Dummy)
if ($Port -eq 0) { $Port = if ($Dummy) { 5179 } else { 5178 } }
if ($Dummy) { . (Join-Path $PSScriptRoot 'test\dummy.ps1') }
$app = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot 'app'))
$test = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot 'test'))
$types = @{ '.html'='text/html; charset=utf-8'; '.js'='text/javascript; charset=utf-8'; '.css'='text/css; charset=utf-8'; '.png'='image/png'; '.webmanifest'='application/manifest+json; charset=utf-8' }
$listener = New-Object Net.HttpListener
$listener.Prefixes.Add("http://localhost:$Port/")
$ErrorActionPreference = "Stop"
$listener.Start()
Write-Host "http://localhost:$Port/  (Ctrl+C to stop)"
try {
  while ($listener.IsListening) {
    $pending = $listener.GetContextAsync()
    while (-not $pending.Wait(300)) { }
    $ctx = $pending.Result
    try {
      $path = [Uri]::UnescapeDataString($ctx.Request.Url.AbsolutePath)
      if ($Dummy -and $path.StartsWith('/__dummy/')) { Invoke-Dummy $ctx $path; continue }
      if ($Dummy -and $path -eq '/sw.js') { $ctx.Response.StatusCode = 404; continue }
      $root = $app
      if ($path.StartsWith('/__test/')) { $root = $test; $path = $path.Substring(7) }
      if ($path.EndsWith('/')) { $path += 'index.html' }
      $file = [IO.Path]::GetFullPath((Join-Path $root $path.TrimStart('/')))
      if ($file.StartsWith($root + '\') -and (Test-Path -LiteralPath $file -PathType Leaf)) {
        $bytes = [IO.File]::ReadAllBytes($file)
        $type = $types[[IO.Path]::GetExtension($file)]
        if ($Dummy -and $file.EndsWith('.js')) { $bytes = [Text.Encoding]::UTF8.GetBytes((Convert-ForDummy ([Text.Encoding]::UTF8.GetString($bytes)))) }
        if ($type) { $ctx.Response.ContentType = $type }
        $ctx.Response.Headers.Add('Cache-Control', 'no-cache')
        $ctx.Response.ContentLength64 = $bytes.Length
        $ctx.Response.OutputStream.Write($bytes, 0, $bytes.Length)
      } else { $ctx.Response.StatusCode = 404 }
    } catch { Write-Host $_ } finally { try { $ctx.Response.Close() } catch { } }
  }
} finally { $listener.Stop() }
