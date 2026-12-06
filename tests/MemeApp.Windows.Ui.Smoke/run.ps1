param([switch]$Tls, [switch]$AccountLinks, [switch]$JournalOnly, [switch]$FirstUseOnly)

$ErrorActionPreference = 'Stop'
$serverPort = if ($Tls) { 35545 } else { 35544 }
$serverMode = if ($Tls) { '--tls-disposable-test-only' } else { '--insecure-disposable-test-only' }
foreach ($port in @($serverPort, 39791)) {
    if (Get-NetTCPConnection -LocalPort $port -State Listen -ErrorAction SilentlyContinue) {
        throw "Test port $port is occupied; no existing process will be stopped."
    }
}
$ffmpeg = Get-Command ffmpeg -ErrorAction SilentlyContinue
if (-not $ffmpeg) { throw 'ffmpeg is required to generate isolated test media.' }
$base = Join-Path "$env:LOCALAPPDATA\Temp\opencode" ("memeapp-ui-" + [guid]::NewGuid().ToString('N'))
$serverRoot = Join-Path $base 'server'
$clientRoot = Join-Path $base 'client'
$profile = Join-Path $base 'webview'
New-Item -ItemType Directory -Path $serverRoot, $clientRoot, $profile -Force | Out-Null
$image = Join-Path $base 'synthetic.png'
[IO.File]::WriteAllBytes($image, [Convert]::FromBase64String('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+/l2kAAAAASUVORK5CYII='))
$video = Join-Path $base 'synthetic-video.mp4'
$gif = Join-Path $base 'synthetic-animation.gif'
$server = $null
$app = $null
try {
    & $ffmpeg.Source -hide_banner -loglevel error -f lavfi -i 'color=c=red:s=32x32:r=4:d=1' -c:v libx264 -pix_fmt yuv420p -movflags +faststart $video
    if ($LASTEXITCODE -ne 0) { throw 'Test video generation failed.' }
    # Keep a playable MP4 and append synthetic padding to exercise a file larger than the old 8 MB cap.
    $padding = New-Object byte[] 1048576
    $stream = [IO.File]::Open($video, [IO.FileMode]::Append, [IO.FileAccess]::Write, [IO.FileShare]::None)
    try { for ($i = 0; $i -lt 9; $i++) { $stream.Write($padding, 0, $padding.Length) } }
    finally { $stream.Dispose() }
    & $ffmpeg.Source -hide_banner -loglevel error -f lavfi -i 'color=c=blue:s=32x32:r=4:d=1' $gif
    if ($LASTEXITCODE -ne 0) { throw 'Test GIF generation failed.' }
    $serverExe = Resolve-Path 'src/dotnet/Apps/MemeApp.Local.Server/bin/Debug/net10.0/MemeApp.Local.Server.exe'
    $serverLog = Join-Path $base 'server.log'
    $server = Start-Process -FilePath $serverExe -ArgumentList @($serverMode, '--root', ('"' + $serverRoot + '"')) -PassThru -WindowStyle Hidden -RedirectStandardOutput $serverLog
    $ready = $false
    for ($i = 0; $i -lt 50; $i++) {
        if ($server.HasExited) { throw 'Test server exited.' }
        if (Get-NetTCPConnection -LocalPort $serverPort -State Listen -ErrorAction SilentlyContinue) { $ready = $true; break }
        Start-Sleep -Milliseconds 200
    }
    if (-not $ready) { throw 'Test server did not start.' }
    if ($Tls) {
        $pin = Select-String -Path $serverLog -Pattern 'TLS test certificate SHA-256 pin: ([0-9A-F]{64})'
        if (-not $pin) { throw 'Test server did not report its public TLS pin.' }
        $env:TEST_TLS_PIN = $pin.Matches[0].Groups[1].Value
    }
    $env:WEBVIEW2_USER_DATA_FOLDER = $profile
    $env:WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS = '--remote-debugging-port=39791'
    $env:MEMEAPP_TEST_ISOLATED_ROOT = $clientRoot
    $exe = Resolve-Path 'src/dotnet/Apps/MemeApp.Apps.Mobile/bin/Debug/net10.0-windows10.0.19041.0/win-x64/MemeApp.Apps.Mobile.exe'
    $app = Start-Process -FilePath $exe -PassThru
    $targets = $null
    for ($i = 0; $i -lt 50; $i++) {
        if ($app.HasExited) { throw 'Application exited.' }
        try {
            $targets = Invoke-RestMethod 'http://127.0.0.1:39791/json/list' -TimeoutSec 1
            if ($targets) { break }
        }
        catch {}
        Start-Sleep -Milliseconds 200
    }
    if (-not $targets) { throw 'Own WebView debug endpoint unavailable.' }
    $env:TEST_WEBVIEW_WS = $targets[0].webSocketDebuggerUrl
    $env:TEST_MAILBOX = Join-Path $serverRoot 'mailbox'
    $env:TEST_IMAGE = $image
    $env:TEST_VIDEO = $video
    $env:TEST_GIF = $gif
    $env:TEST_CLIENT_ROOT = $clientRoot
    $env:TEST_SERVER_PID = $server.Id
    $env:TEST_SERVER_EXE = $serverExe.Path
    $env:TEST_SERVER_ROOT = $serverRoot
    $env:TEST_SERVER_PORT = $serverPort
    $env:TEST_SERVER_MODE = $serverMode
    $env:TEST_VERIFY_EXE = (Resolve-Path 'tests/MemeApp.Local.External.Smoke/bin/Debug/net10.0/MemeApp.Local.External.Smoke.exe').Path
    if ($AccountLinks) { $env:TEST_ACCOUNT_LINKS = '1' }
    if ($JournalOnly) { $env:TEST_JOURNAL_ONLY = '1' }
    if ($FirstUseOnly) { $env:TEST_FIRST_USE_ONLY = '1' }
    node tests/MemeApp.Windows.Ui.Smoke/run.cjs
    if ($LASTEXITCODE -ne 0) { throw 'Isolated UI smoke failed.' }
}
finally {
    if ($app -and -not $app.HasExited) {
        $null = $app.CloseMainWindow()
        Start-Sleep -Milliseconds 500
        $app.Refresh()
        if (-not $app.HasExited) { Stop-Process -Id $app.Id -Force }
    }
    if ($server) {
        $server.Refresh()
        if (-not $server.HasExited) { Stop-Process -Id $server.Id -Force }
    }
    foreach ($name in @('TEST_ACCOUNT_LINKS', 'TEST_JOURNAL_ONLY', 'TEST_FIRST_USE_ONLY', 'TEST_WEBVIEW_WS', 'TEST_MAILBOX', 'TEST_IMAGE', 'TEST_VIDEO', 'TEST_GIF', 'TEST_CLIENT_ROOT', 'TEST_SERVER_PID', 'TEST_SERVER_EXE', 'TEST_SERVER_ROOT', 'TEST_SERVER_PORT', 'TEST_SERVER_MODE', 'TEST_TLS_PIN', 'TEST_VERIFY_EXE', 'WEBVIEW2_USER_DATA_FOLDER', 'WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS', 'MEMEAPP_TEST_ISOLATED_ROOT')) {
        Remove-Item "Env:$name" -ErrorAction SilentlyContinue
    }
    Write-Host "Isolated UI test artifacts retained at $base"
}
