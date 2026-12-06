$ErrorActionPreference = 'Stop'
if (Get-NetTCPConnection -LocalPort 35545 -State Listen -ErrorAction SilentlyContinue) {
    throw 'Test port 35545 is occupied; no existing process will be stopped.'
}
$temp = Join-Path $env:LOCALAPPDATA 'Temp\opencode'
$root = Join-Path $temp ('memeapp-aspire-' + [guid]::NewGuid().ToString('N'))
$log = Join-Path $temp ('aspire-test-' + [guid]::NewGuid().ToString('N') + '.log')
$errorLog = $log + '.err'
New-Item -ItemType Directory -Path $root | Out-Null
$env:MEMEAPP_ASPIRE_TEST_ROOT = $root
$env:ASPIRE_DASHBOARD_UNSECURED_ALLOW_ANONYMOUS = 'false'
# This one-off test contains only synthetic data and keeps the dashboard authenticated.
# Resource-service transport is HTTP on loopback because this machine lacks a dev certificate.
$env:ASPIRE_ALLOW_UNSECURED_TRANSPORT = 'true'
$hostProcess = $null
$serverPid = $null
try {
    $hostExe = Resolve-Path 'src/dotnet/Apps/MemeApp.Local.AppHost/bin/Debug/net10.0/MemeApp.Local.AppHost.exe'
    $clientExe = Resolve-Path 'tests/MemeApp.Local.External.Smoke/bin/Debug/net10.0/MemeApp.Local.External.Smoke.exe'
    $hostProcess = Start-Process -FilePath $hostExe -PassThru -WindowStyle Hidden -RedirectStandardOutput $log -RedirectStandardError $errorLog
    $ready = $false
    for ($i = 0; $i -lt 100; $i++) {
        $hostProcess.Refresh()
        if ($hostProcess.HasExited) { throw 'Isolated AppHost exited before server started.' }
        if ((Get-NetTCPConnection -LocalPort 35545 -State Listen -ErrorAction SilentlyContinue) -and (Test-Path (Join-Path $root '.test-host.pid'))) {
            $ready = $true
            break
        }
        Start-Sleep -Milliseconds 200
    }
    if (-not $ready) { throw 'Isolated AppHost server did not start.' }
    $listener = Get-NetTCPConnection -LocalPort 35545 -State Listen | Select-Object -First 1
    $pidFromTestFile = [int](Get-Content (Join-Path $root '.test-host.pid') -Raw)
    $candidate = Get-Process -Id $pidFromTestFile -ErrorAction Stop
    if ($listener.OwningProcess -ne $pidFromTestFile -or $candidate.ProcessName -ne 'MemeApp.Local.Server' -or $listener.LocalAddress -ne '127.0.0.1') {
        throw 'Listener does not match the marked loopback test server.'
    }
    $serverPid = $pidFromTestFile
    # TOFU is used solely to test this just-created process on its verified loopback port.
    # Never use this observation to provision a real application's trusted pin.
    $pin = & $clientExe --observe-test-tls
    if ($LASTEXITCODE -ne 0 -or $pin -notmatch '^[0-9A-F]{64}$') { throw 'Cannot obtain test certificate pin.' }
    & $clientExe --tls $pin $root
    if ($LASTEXITCODE -ne 0) { throw 'AppHost Fusion RPC test failed.' }
    Write-Output 'PASS: isolated Aspire AppHost started its marked loopback TLS server and Fusion RPC'
}
finally {
    if ($serverPid) { Stop-Process -Id $serverPid -Force -ErrorAction SilentlyContinue }
    if ($hostProcess) {
        # Stop only descendants of this test host, never other existing processes.
        $processes = @(Get-CimInstance Win32_Process)
        $owned = New-Object 'System.Collections.Generic.HashSet[uint32]'
        [void]$owned.Add([uint32]$hostProcess.Id)
        do {
            $changed = $false
            foreach ($process in $processes) {
                if ($owned.Contains([uint32]$process.ParentProcessId) -and $owned.Add([uint32]$process.ProcessId)) { $changed = $true }
            }
        } while ($changed)
        foreach ($id in @($owned | Where-Object { $_ -ne $hostProcess.Id })) {
            Stop-Process -Id $id -Force -ErrorAction SilentlyContinue
        }
        $hostProcess.Refresh()
        if (-not $hostProcess.HasExited) { Stop-Process -Id $hostProcess.Id -Force -ErrorAction SilentlyContinue }
    }
    foreach ($name in @('MEMEAPP_ASPIRE_TEST_ROOT', 'ASPIRE_DASHBOARD_UNSECURED_ALLOW_ANONYMOUS', 'ASPIRE_ALLOW_UNSECURED_TRANSPORT')) {
        Remove-Item "Env:$name" -ErrorAction SilentlyContinue
    }
    # Aspire logs can contain dashboard credentials: never read them; discard only our own temporary files.
    if (Test-Path $root) { Remove-Item -LiteralPath $root -Recurse -Force -ErrorAction SilentlyContinue }
    foreach ($file in @($log, $errorLog)) {
        if (Test-Path $file) { Remove-Item -LiteralPath $file -Force -ErrorAction SilentlyContinue }
    }
}
exit 0
