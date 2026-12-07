$ErrorActionPreference = 'Stop'
$id = [guid]::NewGuid().ToString('N')
$name = "ma15-spike-$id"
$temp = Join-Path $env:TEMP $name
$db = $null
$runner = $null
$network = $null
$password = [guid]::NewGuid().ToString('N') + [guid]::NewGuid().ToString('N')
$pgImage = 'postgres@sha256:468e1f126ca5af849799cda06ac9b03d8090aae9fa5163408b3e8da44fad0702'
$runtimeImage = 'mcr.microsoft.com/dotnet/runtime@sha256:116e9caba2b281671b9157a5ca8d1171ec0868b5cd00272500ab13a6dc384a48'

function Invoke-Checked {
    & $args[0] $args[1..($args.Length - 1)]
    if ($LASTEXITCODE -ne 0) { throw "Command failed with exit code $LASTEXITCODE" }
}

try {
    New-Item -ItemType Directory -Path $temp | Out-Null
    Invoke-Checked dotnet publish "$PSScriptRoot/Spike.csproj" -c Release -o $temp --nologo -p:RestoreLockedMode=true
    $network = docker network create --internal $name
    if ($LASTEXITCODE -ne 0) { throw 'Network creation failed' }
    $db = docker create --name "$name-db" --network $network --network-alias db --memory 512m --cpus 1 --pids-limit 128 --tmpfs /var/lib/postgresql/data:rw,nosuid,nodev,size=128m --tmpfs /var/run/postgresql:rw,nosuid,nodev,size=8m -e POSTGRES_USER=spike -e POSTGRES_DB=spike -e "POSTGRES_PASSWORD=$password" $pgImage
    if ($LASTEXITCODE -ne 0) { throw 'Database creation failed' }
    Invoke-Checked docker start $db | Out-Null
    $ready = $false
    for ($i = 0; $i -lt 60; $i++) {
        docker exec $db pg_isready -q -U spike -d spike
        if ($LASTEXITCODE -eq 0) { $ready = $true; break }
        Start-Sleep -Seconds 1
    }
    if (-not $ready) { throw 'PostgreSQL readiness timeout' }
    $runner = docker create --name "$name-runner" --network $network --memory 512m --cpus 1 --pids-limit 128 --tmpfs /tmp:rw,nosuid,nodev,size=128m -e "SPIKE_PASSWORD=$password" --entrypoint sleep $runtimeImage 600
    if ($LASTEXITCODE -ne 0) { throw 'Runner creation failed' }
    Invoke-Checked docker start $runner | Out-Null
    Invoke-Checked docker exec $runner mkdir /app
    Invoke-Checked docker cp "$temp/." "${runner}:/app/"
    Invoke-Checked docker exec $runner dotnet /app/Spike.dll
}
finally {
    $cleanupFailed = $false
    if ($runner) { docker rm -f $runner | Out-Null; if ($LASTEXITCODE -ne 0) { $cleanupFailed = $true; Write-Warning "Runner cleanup failed: $runner" } }
    if ($db) { docker rm -f $db | Out-Null; if ($LASTEXITCODE -ne 0) { $cleanupFailed = $true; Write-Warning "Database cleanup failed: $db" } }
    if ($network) { docker network rm $network | Out-Null; if ($LASTEXITCODE -ne 0) { $cleanupFailed = $true; Write-Warning "Network cleanup failed: $network" } }
    if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp -Recurse -Force }
    if ($cleanupFailed) { throw 'Docker cleanup incomplete; inspect the reported IDs.' }
}
