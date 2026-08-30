#Requires -Version 7
param(
    [int]$Port = 8090,
    [string]$Password = 'test-pass-123'
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$webDll = Join-Path $root 'FxcmCli.Web/bin/Release/net8.0/win-x64/FxcmCli.Web.dll'
$cliExe = Join-Path $root 'pub-win/fxcmcli.exe'
$dataDir = Join-Path ([IO.Path]::GetTempPath()) "fxcmweb-test-$PID"
Remove-Item -Recurse -Force $dataDir -ErrorAction SilentlyContinue

$psi = [Diagnostics.ProcessStartInfo]::new()
$psi.FileName = 'dotnet'
$psi.Arguments = "`"$webDll`""
$psi.Environment['ASPNETCORE_URLS'] = "http://127.0.0.1:$Port"
$psi.Environment['FXCMWEB_PASSWORD'] = $Password
$psi.Environment['FXCMCLI_BIN'] = $cliExe
$psi.Environment['FXCMWEB_DATA_DIR'] = $dataDir
$psi.UseShellExecute = $false
$psi.WorkingDirectory = Split-Path $webDll
$web = [Diagnostics.Process]::Start($psi)

function Fail($msg) {
    if ($web -and !$web.HasExited) { try { $web.Kill($true) } catch {} }
    Write-Host "FAIL: $msg" -ForegroundColor Red
    exit 1
}
try {
    $base = "http://127.0.0.1:$Port"
    $ok = $false
    foreach ($i in 1..50) {
        try { Invoke-RestMethod "$base/healthz" -TimeoutSec 2 | Out-Null; $ok = $true; break }
        catch { Start-Sleep -Milliseconds 300 }
    }
    if (-not $ok) { Fail 'service not up' }
    Write-Host '[ok] healthz'

    try { Invoke-RestMethod "$base/api/profiles" | Out-Null; Fail 'profiles unauth reachable' }
    catch { if ($_.Exception.Response.StatusCode -ne 401) { Fail "expected 401 got $($_.Exception.Response.StatusCode)" } }
    Write-Host '[ok] unauth -> 401'

    $body = @{ password = 'wrong' } | ConvertTo-Json
    try { Invoke-RestMethod "$base/api/auth/login" -Method Post -Body $body -ContentType 'application/json' | Out-Null; Fail 'wrong password accepted' }
    catch { if ($_.Exception.Response.StatusCode -ne 401) { Fail 'expected 401 wrong pw' } }
    Write-Host '[ok] wrong password rejected'

    $body = @{ password = $Password } | ConvertTo-Json
    $sess = $null
    $r = Invoke-WebRequest "$base/api/auth/login" -Method Post -Body $body -ContentType 'application/json' -SessionVariable sess -SkipHttpErrorCheck
    if ($r.StatusCode -ne 200) { Fail "login failed $($r.StatusCode)" }
    Write-Host '[ok] login ok, cookie set'

    $profiles = Invoke-RestMethod "$base/api/profiles" -WebSession $sess
    Write-Host "[ok] profiles count=$($profiles.Count)"

    $r = Invoke-RestMethod "$base/api/sessions" -Method Post -Body (@{ profileId = 987654 } | ConvertTo-Json) -ContentType 'application/json' -WebSession $sess
    $sid = $r.id
    Write-Host "[ok] session created id=$sid"

    $ws = [System.Net.WebSockets.ClientWebSocket]::new()
    $ws.Options.SetRequestHeader('Cookie', ($sess.Cookies.GetCookieHeader($base)))
    $ct = [Threading.CancellationToken]::None
    $ws.ConnectAsync([Uri]"ws://127.0.0.1:$Port/ws/term/$sid", $ct).Wait()
    if ($ws.State -ne 'Open') { Fail 'ws not open' }
    Write-Host '[ok] websocket open'

    $buf = New-Object byte[] 65536
    $all = ''
    $deadline = [DateTime]::UtcNow.AddSeconds(15)
    while ([DateTime]::UtcNow -lt $deadline -and $all -notmatch '\[fxcmcli') {
        $seg = [ArraySegment[byte]]::new($buf)
        $res = $ws.ReceiveAsync($seg, $ct).Result
        if ($res.MessageType -eq [System.Net.WebSockets.WebSocketMessageType]::Close) { break }
        $all += [Text.Encoding]::UTF8.GetString($buf, 0, $res.Count)
    }
    Write-Host "[ws output] $($all -replace "`n", ' | ')"
    if ($all -notmatch 'not found|Profile with id') { Fail 'did not receive expected cli error output' }
    if ($all -notmatch '\[fxcmcli') { Fail 'no exit notice received' }

    $closeInfo = $null
    try {
        $seg2 = [ArraySegment[byte]]::new($buf)
        $res2 = $ws.ReceiveAsync($seg2, $ct).Result
        $closeInfo = $res2
    } catch {}
    if ($closeInfo -and $closeInfo.MessageType -eq [System.Net.WebSockets.WebSocketMessageType]::Close) {
        $code = if ($null -ne $closeInfo.CloseStatus) { [int]$closeInfo.CloseStatus } else { -1 }
        Write-Host "[ok] server close code=$code desc='$($closeInfo.CloseStatusDescription)'"
        if ($code -ne 4000) { Fail "expected close code 4000 got $code" }
    } else { Fail 'no close frame from server' }
    Write-Host '[ok] exit detected + close 4000'

    $r2 = Invoke-RestMethod "$base/api/sessions" -Method Post -Body (@{ profileId = -1; mode = 'removeprofile' } | ConvertTo-Json) -ContentType 'application/json' -WebSession $sess
    $sid2 = $r2.id
    $ws2 = [System.Net.WebSockets.ClientWebSocket]::new()
    $ws2.Options.SetRequestHeader('Cookie', ($sess.Cookies.GetCookieHeader($base)))
    $ws2.ConnectAsync([Uri]"ws://127.0.0.1:$Port/ws/term/$sid2", $ct).Wait()

    function Read-Until($socket, [string]$pattern, [int]$seconds) {
        $acc = ''
        $dl = [DateTime]::UtcNow.AddSeconds($seconds)
        $b = New-Object byte[] 65536
        while ([DateTime]::UtcNow -lt $dl) {
            $sg = [ArraySegment[byte]]::new($b)
            $rr = $socket.ReceiveAsync($sg, $ct).Result
            if ($rr.MessageType -eq [System.Net.WebSockets.WebSocketMessageType]::Close) { break }
            $acc += [Text.Encoding]::UTF8.GetString($b, 0, $rr.Count)
            if ($acc -match $pattern) { return $acc }
        }
        return $acc
    }
    $out1 = Read-Until $ws2 'enter profileId' 10
    if ($out1 -notmatch 'enter profileId') { Fail "interactive prompt missing: [$out1]" }
    Write-Host '[ok] interactive prompt received'

    $bytes = [Text.Encoding]::UTF8.GetBytes("abc`n")
    $ws2.SendAsync([ArraySegment[byte]]::new($bytes), [System.Net.WebSockets.WebSocketMessageType]::Text, $true, $ct).Wait()
    $out2 = Read-Until $ws2 '\[fxcmcli' 10
    if ($out2 -notmatch 'Invalid profileId') { Fail "stdin roundtrip failed: [$out2]" }
    Write-Host '[ok] stdin roundtrip -> cli processed input and exited'

    Invoke-RestMethod "$base/api/sessions/$sid2" -Method Delete -WebSession $sess | Out-Null
    Write-Host '[ok] session delete'

    $lives = Invoke-RestMethod "$base/api/live/sessions" -WebSession $sess -SkipHttpErrorCheck
    Write-Host '[ok] legacy live endpoints removed (expect 404 next)'
    try { Invoke-RestMethod "$base/api/live/sessions" -WebSession $sess | Out-Null; Fail 'legacy live endpoint still exists' }
    catch { $code = [int]$_.Exception.Response.StatusCode; if ($code -ne 404) { Fail "expected 404 for removed live endpoint, got $code" } }

    $nt = Invoke-RestMethod "$base/api/notify/test" -Method Post -WebSession $sess -SkipHttpErrorCheck
    if ($nt.ok -ne $false) { Fail "notify test should report not-configured, got $($nt | ConvertTo-Json -Compress)" }
    Write-Host '[ok] notify test endpoint responds (unconfigured -> ok=false)'

    Write-Host 'ALL SMOKE TESTS PASSED' -ForegroundColor Green
}
finally {
    if ($web -and !$web.HasExited) { try { $web.Kill($true) } catch {} }
    Get-Process fxcmcli -ErrorAction SilentlyContinue | Where-Object { $_.Path -like '*pub-win*' } | Stop-Process -Force -ErrorAction SilentlyContinue
    Start-Sleep -Milliseconds 500
    Remove-Item -Recurse -Force $dataDir -ErrorAction SilentlyContinue
}
