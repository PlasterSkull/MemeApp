$ErrorActionPreference = 'Stop'
$id = [guid]::NewGuid().ToString('N')
$name = "fusion-fixture-$id"
$password = [guid]::NewGuid().ToString('N') + [guid]::NewGuid().ToString('N')
$marker = [guid]::NewGuid().ToString('N')
$pgImage = 'postgres@sha256:468e1f126ca5af849799cda06ac9b03d8090aae9fa5163408b3e8da44fad0702'
$sdkImage = 'mcr.microsoft.com/dotnet/sdk@sha256:8a90a473da5205a16979de99d2fc20975e922c68304f5c79d564e666dc3982fc'
$db = $null; $runner = $null; $network = $null; $buildNetwork = $null
function Check { if ($LASTEXITCODE -ne 0) { throw "Command failed: $args (exit $LASTEXITCODE)" } }
try {
    $network = docker network create --internal $name; Check 'network create'
    $buildNetwork = docker network create "$name-build"; Check 'build network create'
    $db = docker create --pull never --name "$name-db" --network $network --memory 512m --pids-limit 128 --tmpfs /var/lib/postgresql/data:rw,nosuid,nodev,size=128m --tmpfs /var/run/postgresql:rw,nosuid,nodev,size=8m -e POSTGRES_USER=fixture -e POSTGRES_DB=fixture -e "POSTGRES_PASSWORD=$password" $pgImage; Check 'db create'
    docker start $db | Out-Null; Check 'db start'
    $ready = $false
    for ($i=0; $i -lt 60; $i++) { docker exec $db pg_isready -q -U fixture -d fixture; if ($LASTEXITCODE -eq 0) { $ready=$true; break }; Start-Sleep 1 }
    if (!$ready) { throw 'Postgres not ready' }
    docker exec $db psql -U fixture -d fixture -v ON_ERROR_STOP=1 -c "COMMENT ON DATABASE fixture IS '$marker'" | Out-Null; Check 'database marker'
    $runner = docker create --pull never --name "$name-build-run" --network $buildNetwork --memory 2g --pids-limit 256 --tmpfs /tmp:rw,nosuid,nodev,size=256m -e DOTNET_CLI_TELEMETRY_OPTOUT=1 -e DOTNET_GENERATE_ASPNET_CERTIFICATE=false --entrypoint sleep $sdkImage 1800; Check 'runner create'
    docker start $runner | Out-Null; Check 'runner start'
    docker exec $runner mkdir /fixture; Check 'mkdir'
    docker cp "$PSScriptRoot/." "${runner}:/fixture"; Check 'copy sources'
    docker exec -w /fixture $runner dotnet restore src/dotnet/Domains/Users/MemeApp.Users.Core/MemeApp.Users.Core.csproj --locked-mode --configfile /fixture/NuGet.Config -p:NuGetAudit=false; Check 'locked restore'
    docker exec -w /fixture $runner dotnet build src/dotnet/Domains/Users/MemeApp.Users.Core/MemeApp.Users.Core.csproj -c Release --no-restore --nologo; Check 'container build'
    docker network disconnect $buildNetwork $runner; Check 'disconnect build network'
    docker network connect $network $runner; Check 'connect isolated network'
    $di = docker inspect $db | ConvertFrom-Json
    $ri = docker inspect $runner | ConvertFrom-Json
    $ni = docker network inspect $network | ConvertFrom-Json
    if (!$ni[0].Internal) { throw 'network not internal' }
    foreach ($c in @($di[0],$ri[0])) {
        if ($c.HostConfig.Privileged -or $c.HostConfig.Binds -or $c.HostConfig.PortBindings.PSObject.Properties.Count) { throw 'unexpected binds, ports, or privilege' }
        if (@($c.Mounts | Where-Object { $_.Type -ne 'tmpfs' }).Count -ne 0) { throw 'unexpected persistent mount' }
        if (@($c.NetworkSettings.Networks.PSObject.Properties).Count -ne 1 -or !$c.NetworkSettings.Networks.$name) { throw 'unexpected network' }
    }
    $ip = $di[0].NetworkSettings.Networks.$name.IPAddress
    if (!$ip) { throw 'no inspected db address' }
    Write-Output "INSPECT db=$db runner=$runner network=$network db-ip=$ip internal=true no-host-bindings=true"
    docker exec -e "FIXTURE_PASSWORD=$password" -e "FIXTURE_MARKER=$marker" -e "FIXTURE_DB_IP=$ip" $runner dotnet /fixture/src/dotnet/Domains/Users/MemeApp.Users.Core/bin/Release/net10.0/MemeApp.Users.Core.dll
    Check 'experiment'
    Write-Output 'EXPERIMENT exit=0'
}
finally {
    $failed = $false
    if ($runner) { docker rm -f $runner | Out-Null; if ($LASTEXITCODE -ne 0) { $failed=$true; Write-Warning "cleanup runner $runner failed" } else { Write-Output "CLEANUP runner=$runner exit=0" } }
    if ($db) { docker rm -f $db | Out-Null; if ($LASTEXITCODE -ne 0) { $failed=$true; Write-Warning "cleanup db $db failed" } else { Write-Output "CLEANUP db=$db exit=0" } }
    if ($buildNetwork) { docker network rm $buildNetwork | Out-Null; if ($LASTEXITCODE -ne 0) { $failed=$true; Write-Warning "cleanup build network $buildNetwork failed" } else { Write-Output "CLEANUP build network=$buildNetwork exit=0" } }
    if ($network) { docker network rm $network | Out-Null; if ($LASTEXITCODE -ne 0) { $failed=$true; Write-Warning "cleanup network $network failed" } else { Write-Output "CLEANUP network=$network exit=0" } }
    if ($failed) { throw 'ID-scoped cleanup failed' }
    if ($runner -and (docker ps -aq --no-trunc | Where-Object { $_ -eq $runner })) { throw 'runner remains' }
    if ($db -and (docker ps -aq --no-trunc | Where-Object { $_ -eq $db })) { throw 'db remains' }
    if ($network -and (docker network ls -q --no-trunc | Where-Object { $_ -eq $network })) { throw 'network remains' }
    if ($buildNetwork -and (docker network ls -q --no-trunc | Where-Object { $_ -eq $buildNetwork })) { throw 'build network remains' }
    Write-Output 'CLEANUP verified own container and network IDs absent'
}
