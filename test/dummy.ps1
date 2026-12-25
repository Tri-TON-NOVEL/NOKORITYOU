# Fake Google (login + Drive appDataFolder) used by serve.ps1 -Dummy. In memory only, nothing leaves this PC.
$script:files = [ordered]@{}
$script:names = @{}
$script:tokens = @{}
$script:codes = @{}
$script:refresh = @{}
Add-Type -AssemblyName System.Web
$script:denyLogin = $false
$script:nextId = 1

# Point the app at the fake endpoints while serving. Files on disk are not changed.
function Convert-ForDummy([string]$text) {
  $text = $text.Replace('https://accounts.google.com/gsi/client', '/__dummy/gsi')
  $text = $text.Replace('https://www.googleapis.com/drive/', '/__dummy/drive/').Replace('https://www.googleapis.com/upload/', '/__dummy/upload/')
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
    '/__dummy/token' {
      $f = [Web.HttpUtility]::ParseQueryString((New-Object IO.StreamReader($r.InputStream, [Text.Encoding]::UTF8)).ReadToEnd())
      if (-not $f['client_id'] -or -not $f['client_secret']) { Send-Text $ctx '{"error":"invalid_client"}' 401; return }
      $extra = ''
      if ($f['grant_type'] -eq 'authorization_code') {
        $sha = [Security.Cryptography.SHA256]::Create().ComputeHash([Text.Encoding]::ASCII.GetBytes("$($f['code_verifier'])"))
        $want = [Convert]::ToBase64String($sha).TrimEnd('=').Replace('+', '-').Replace('/', '_')
        if (-not $f['code'] -or $script:codes[$f['code']] -ne $want) { Send-Text $ctx '{"error":"invalid_grant"}' 400; return }
        $script:codes.Remove($f['code'])
        $rt = [Guid]::NewGuid().ToString('N'); $script:refresh[$rt] = $true
        $extra = ",`"refresh_token`":`"$rt`""
      } elseif (-not $f['refresh_token'] -or -not $script:refresh.ContainsKey($f['refresh_token'])) { Send-Text $ctx '{"error":"invalid_grant"}' 400; return }
      $t = [Guid]::NewGuid().ToString('N'); $script:tokens[$t] = $true
      Send-Text $ctx "{`"access_token`":`"$t`",`"expires_in`":3599,`"scope`":`"https://www.googleapis.com/auth/drive.appdata`"$extra}"
      return
    }
    '/__dummy/gsi' {
      Send-Text $ctx @'
window.google = { accounts: { oauth2: { initTokenClient: (c) => ({ async requestAccessToken(o) {
  window.dummyLogins = (window.dummyLogins || []).concat(o);
  const q = new URLSearchParams({ response_type: 'token', client_id: c.client_id, scope: c.scope, state: 'x', redirect_uri: 'text' });
  const text = await (await fetch('/__dummy/auth?' + q)).text();
  const p = Object.fromEntries(new URLSearchParams(text));
  if (p.error) c.error_callback({ type: 'popup_closed' }); else c.callback(p);
} }) } } };
'@
      $ctx.Response.ContentType = 'text/javascript; charset=utf-8'
      return
    }
    '/__dummy/revoke' { $script:tokens = @{}; $script:refresh = @{}; Send-Text $ctx '{}'; return }
    '/__dummy/reset' { $script:files.Clear(); $script:tokens = @{}; $script:refresh = @{}; $script:denyLogin = $false; Send-Text $ctx '{}'; return }
    '/__dummy/auth' {
      $state = [Uri]::EscapeDataString($q['state'])
      if ($q['response_type'] -eq 'code') {
        $c = [Guid]::NewGuid().ToString('N')
        $script:codes[$c] = $q['code_challenge']
        $ctx.Response.StatusCode = 302
        $ctx.Response.Headers.Add('Location', "$($q['redirect_uri'])?code=$c&state=$state")
        return
      }
      if ($q['response_type'] -ne 'token' -or -not $q['client_id']) { Send-Text $ctx 'bad request' 400; return }
      if ($script:denyLogin) {
        $hash = "error=interaction_required&state=$state"
      } else {
        $t = [Guid]::NewGuid().ToString('N')
        $script:tokens[$t] = $true
        $hash = "access_token=$t&token_type=Bearer&expires_in=3600&scope=$([Uri]::EscapeDataString($q['scope']))&state=$state"
      }
      if ($q['redirect_uri'] -eq 'text') { Send-Text $ctx $hash; return }
      $ctx.Response.StatusCode = 302
      $ctx.Response.Headers.Add('Location', "$($q['redirect_uri'])#$hash")
      return
    }
    '/__dummy/expire' { $script:tokens = @{}; Send-Text $ctx '{}'; return }
    '/__dummy/deny' { $script:denyLogin = $q['on'] -eq '1'; Send-Text $ctx '{}'; return }
    '/__dummy/names' { Send-Text $ctx (@($script:files.Keys | ForEach-Object { $script:names[$_] }) -join "`n"); return }
    '/__dummy/dump' { Send-Text $ctx ('[' + (@($script:files.Values) -join ',') + ']'); return }
  }
  $token = "$($r.Headers['Authorization'])" -replace '^Bearer ', ''
  if (-not $token -or -not $script:tokens.ContainsKey($token)) { Send-Text $ctx '{"error":"unauthorized"}' 401; return }
  $body = (New-Object IO.StreamReader($r.InputStream, [Text.Encoding]::UTF8)).ReadToEnd()

  if ($path -eq '/__dummy/drive/v3/about') { Send-Text $ctx '{"user":{"emailAddress":"dummy@example.com"}}'; return }
  if ($path -eq '/__dummy/drive/v3/files') {
    $ids = @($script:files.Keys | ForEach-Object { "{`"id`":`"$_`",`"name`":$(ConvertTo-Json $script:names[$_])}" }) -join ','
    Send-Text $ctx "{`"files`":[$ids]}"; return
  }
  if ($path -eq '/__dummy/upload/drive/v3/files' -and $method -eq 'POST') {
    $sep = "`r`n`r`n"
    $json = ($body -split $sep)[2]
    $json = $json.Substring(0, $json.LastIndexOf("`r`n--"))
    $meta = ($body -split $sep)[1]
    $script:names["f$($script:nextId)"] = (ConvertFrom-Json $meta.Substring(0, $meta.IndexOf("`r`n--"))).name
    $script:files["f$($script:nextId)"] = $json
    $script:nextId++
    Send-Text $ctx '{}'; return
  }
  $id = $path.Substring($path.LastIndexOf('/') + 1)
  if (-not $script:files.Contains($id)) { Send-Text $ctx '{"error":"not found"}' 404; return }
  if ($method -eq 'PATCH' -and $path.StartsWith('/__dummy/drive/')) { $script:names[$id] = (ConvertFrom-Json $body).name; Send-Text $ctx '{}'; return }
  if ($method -eq 'PATCH') { $script:files[$id] = $body; Send-Text $ctx '{}'; return }
  if ($method -eq 'DELETE') { $script:files.Remove($id); $ctx.Response.StatusCode = 204; return }
  Send-Text $ctx $script:files[$id]
}
