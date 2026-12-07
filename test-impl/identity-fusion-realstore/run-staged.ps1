$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$manifest = Join-Path $PSScriptRoot 'INPUT-SHA256.txt'
if ((Get-FileHash -LiteralPath $manifest -Algorithm SHA256).Hash -ne '4F345B55DD3A82650497926AD582A15AB4DC615D9A6AF990BAEBE3A2F8215835') {
    throw 'Unexpected input manifest'
}
$root = 'C:\Users\IvN\AppData\Local\Temp\opencode'
$stage = Join-Path $root ("ma15-realstore-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $stage -ErrorAction Stop | Out-Null
Write-Output "STAGE $stage"
$overlays = @(
    'NuGet.Config',
    'run.ps1',
    'src/dotnet/Domains/Users/MemeApp.Users.Core/MemeApp.Users.Core.csproj',
    'src/dotnet/Domains/Users/MemeApp.Users.Core/Database/Context/UsersDbContext.cs',
    'src/dotnet/Domains/Users/MemeApp.Users.Core/Program.cs',
    'src/dotnet/Domains/Users/MemeApp.Users.Core/packages.lock.json',
    'src/dotnet/Domains/Users/MemeApp.Users.Contracts/packages.lock.json',
    'src/dotnet/Shared/MemeApp.Common/packages.lock.json'
)
foreach ($line in Get-Content -LiteralPath $manifest) {
    if ($line -notmatch '^([A-F0-9]{64})  ([A-Za-z0-9_./-]+)$') { throw 'Malformed manifest line' }
    $expected = $Matches[1]; $relative = $Matches[2]
    if ($relative.Contains('..')) { throw 'Unsafe manifest path' }
    $sourceRoot = if ($relative -in $overlays) { $PSScriptRoot } else { $repo }
    $source = Join-Path $sourceRoot $relative
    $destination = Join-Path $stage $relative
    New-Item -ItemType Directory -Force -Path (Split-Path $destination) | Out-Null
    Copy-Item -LiteralPath $source -Destination $destination -ErrorAction Stop
    if ((Get-FileHash -LiteralPath $destination -Algorithm SHA256).Hash -ne $expected) {
        # Git checkout line endings differ from the original Windows fixture. Only
        # accept a conversion when the final bytes match the recorded hash.
        $bytes = [IO.File]::ReadAllBytes($source)
        $encoding = [Text.Encoding]::GetEncoding(28591)
        $lf = $encoding.GetString($bytes).Replace("`r`n", "`n")
        $matched = $false
        foreach ($candidate in @($lf, $lf.Replace("`n", "`r`n"))) {
            [IO.File]::WriteAllBytes($destination, $encoding.GetBytes($candidate))
            if ((Get-FileHash -LiteralPath $destination -Algorithm SHA256).Hash -eq $expected) { $matched = $true; break }
        }
        if (!$matched) { throw "Input hash mismatch: $relative" }
    }
}
Write-Output 'INPUT all 45 original hashes verified'
& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $stage 'run.ps1')
$code = $LASTEXITCODE
Write-Output "RUNNER process-exit=$code"
if ($code -ne 0) { exit $code }
