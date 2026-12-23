# Fake Google (login + Drive appDataFolder) used by serve.ps1 -Dummy. In memory only, nothing leaves this PC.
$script:files = [ordered]@{}
$script:tokens = @{}
$script:denySilent = $false
$script:nextId = 1

# Point the app at the fake endpoints while serving. Files on disk are not changed.
function Convert-ForDummy([string]$text) {
  $text = $text.Replace('https://accounts.google.com/o/oauth2/v2/auth', '/__dummy/auth')
  $text = $text.Replace('https://www.googleapis.com/', '/__dummy/')
  return ($text -replace "GOOGLE_CLIENT_ID = '[^']*'", "GOOGLE_CLIENT_ID = 'dummy'")
}

function Send-Text($ctx, [string]$text, [int]$status = 200) {
  $b = [Text.Encoding]::UTF8.GetBytes($text)
  $ctx.Response.StatusCode = $status
  $ctx.Response.ContentType = 'application/json; charset=utf-8'
  $ctx.Response.Headers.Add('Cache-Control', 'no-store')
  $ctx.Response.OutputStream.Write($b, 0, $b.Length)
}

function Invoke-Dummy($ctx, [string]$path) {
  $r = $ctx.Request
  $method = $r.HttpMethod
  $q = $r.QueryString
  switch ($path) {
    '/__dummy/auth' {
      $state = [Uri]::EscapeDataString($q['state'])
      if ($q['response_type'] -ne 'token' -or $q['client_id'] -ne 'dummy') { Send-Text $ctx 'bad request' 400; return }
      if ($q['prompt'] -eq 'none' -and ($script:denySilent -or $q['login_hint'] -ne 'dummy@example.com')) {
        $hash = "error=interaction_required&state=$state"
      } else {
        $t = [Guid]::NewGuid().ToString('N')
        $script:tokens[$t] = $true
        $hash = "access_token=$t&token_type=Bearer&expires_in=3600&scope=$([Uri]::EscapeDataString($q['scope']))&state=$state"
      }
      $ctx.Response.StatusCode = 302
      $ctx.Response.Headers.Add('Location', "$($q['redirect_uri'])#$hash")
      return
    }
    '/__dummy/expire' { $script:tokens = @{}; Send-Text $ctx '{}'; return }
    '/__dummy/deny' { $script:denySilent = $q['on'] -eq '1'; Send-Text $ctx '{}'; return }
    '/__dummy/dump' { Send-Text $ctx ('[' + (@($script:files.Values) -join ',') + ']'); return }
  }
  $token = "$($r.Headers['Authorization'])" -replace '^Bearer ', ''
  if (-not $token -or -not $script:tokens.ContainsKey($token)) { Send-Text $ctx '{"error":"unauthorized"}' 401; return }
  $body = (New-Object IO.StreamReader($r.InputStream, [Text.Encoding]::UTF8)).ReadToEnd()

  if ($path -eq '/__dummy/drive/v3/about') { Send-Text $ctx '{"user":{"emailAddress":"dummy@example.com"}}'; return }
  if ($path -eq '/__dummy/drive/v3/files') {
    $ids = @($script:files.Keys | ForEach-Object { "{`"id`":`"$_`"}" }) -join ','
    Send-Text $ctx "{`"files`":[$ids]}"; return
  }
  if ($path -eq '/__dummy/upload/drive/v3/files' -and $method -eq 'POST') {
    $sep = "`r`n`r`n"
    $json = ($body -split $sep)[2]
    $json = $json.Substring(0, $json.LastIndexOf("`r`n--"))
    $script:files["f$($script:nextId)"] = $json
    $script:nextId++
    Send-Text $ctx '{}'; return
  }
  $id = $path.Substring($path.LastIndexOf('/') + 1)
  if (-not $script:files.Contains($id)) { Send-Text $ctx '{"error":"not found"}' 404; return }
  if ($method -eq 'PATCH') { $script:files[$id] = $body; Send-Text $ctx '{}'; return }
  if ($method -eq 'DELETE') { $script:files.Remove($id); $ctx.Response.StatusCode = 204; return }
  Send-Text $ctx $script:files[$id]
}
