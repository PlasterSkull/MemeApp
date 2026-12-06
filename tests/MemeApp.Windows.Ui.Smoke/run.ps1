$ErrorActionPreference = 'Stop'
foreach ($port in @(35544, 39791)) {
    if (Get-NetTCPConnection -LocalPort $port -State Listen -ErrorAction SilentlyContinue) {
        throw "Test port $port is occupied; no existing process will be stopped."
    }
}
$base = Join-Path "$env:LOCALAPPDATA\Temp\opencode" ("memeapp-ui-" + [guid]::NewGuid().ToString('N'))
$serverRoot = Join-Path $base 'server'
$clientRoot = Join-Path $base 'client'
$profile = Join-Path $base 'webview'
New-Item -ItemType Directory -Path $serverRoot, $clientRoot, $profile -Force | Out-Null
$image = Join-Path $base 'synthetic.png'
[IO.File]::WriteAllBytes($image, [Convert]::FromBase64String('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+/l2kAAAAASUVORK5CYII='))
$serverExe = Resolve-Path 'src/dotnet/Apps/MemeApp.Local.Server/bin/Debug/net10.0/MemeApp.Local.Server.exe'
$server = Start-Process -FilePath $serverExe -ArgumentList @('--insecure-disposable-test-only', '--root', ('"' + $serverRoot + '"')) -PassThru -WindowStyle Hidden
$app = $null
try {
    $ready = $false
    for ($i = 0; $i -lt 50; $i++) {
        if ($server.HasExited) { throw 'Test server exited.' }
        if (Get-NetTCPConnection -LocalPort 35544 -State Listen -ErrorAction SilentlyContinue) { $ready = $true; break }
        Start-Sleep -Milliseconds 200
    }
    if (-not $ready) { throw 'Test server did not start.' }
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
    $env:TEST_SERVER_PID = $server.Id
    $env:TEST_SERVER_EXE = $serverExe.Path
    $env:TEST_SERVER_ROOT = $serverRoot
    $env:TEST_VERIFY_EXE = (Resolve-Path 'tests/MemeApp.Local.External.Smoke/bin/Debug/net10.0/MemeApp.Local.External.Smoke.exe').Path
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
    $server.Refresh()
    if (-not $server.HasExited) { Stop-Process -Id $server.Id -Force }
    foreach ($name in @('TEST_WEBVIEW_WS', 'TEST_MAILBOX', 'TEST_IMAGE', 'TEST_SERVER_PID', 'TEST_SERVER_EXE', 'TEST_SERVER_ROOT', 'TEST_VERIFY_EXE', 'WEBVIEW2_USER_DATA_FOLDER', 'WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS', 'MEMEAPP_TEST_ISOLATED_ROOT')) {
        Remove-Item "Env:$name" -ErrorAction SilentlyContinue
    }
    if (Test-Path $base) { Remove-Item -LiteralPath $base -Recurse -Force -ErrorAction SilentlyContinue }
}
