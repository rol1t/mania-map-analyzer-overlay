[CmdletBinding()]
param([switch]$Native)

$ErrorActionPreference = 'Stop'
if ([Environment]::OSVersion.Platform -ne 'Win32NT') { throw 'This suite requires Windows x64.' }
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$run = (Get-Date -Format 'yyyyMMdd-HHmmss-fff') + '-' + $PID
$results = [IO.Directory]::CreateDirectory((Join-Path $root "artifacts/windows-regression/$run")).FullName
Write-Host "Reports: $results"
if ($Native) {
    & (Join-Path $root 'tests/Windows/run.ps1') -ResultsDirectory $results
    exit $LASTEXITCODE
}

$docker = (Get-Command docker.exe -ErrorAction SilentlyContinue).Source
if (!$docker) { $docker = Join-Path $env:ProgramFiles 'Docker/Docker/resources/bin/docker.exe' }
if (!(Test-Path -LiteralPath $docker)) { throw 'Install Docker Desktop for Windows, or use -Native.' }
$engine = & $docker info --format '{{.OSType}}'
if ($LASTEXITCODE -ne 0) { throw 'Docker is unavailable. Start Docker Desktop and select Windows containers.' }
if ($engine -ne 'windows') { throw "Current engine: $engine. Select Switch to Windows containers in Docker Desktop." }

$image = 'mania-overlay-windows-tests:local'
& $docker build --file (Join-Path $root 'tests/Windows/Dockerfile') --tag $image $root
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
& $docker run --rm --memory 4g --mount "type=bind,source=$results,target=C:\reports" `
    --mount 'type=volume,source=mania-overlay-nuget,target=C:\nuget' $image
exit $LASTEXITCODE
