[CmdletBinding()]
param([Parameter(Mandatory)][string]$ResultsDirectory)

$ErrorActionPreference = 'Stop'
if ([Environment]::OSVersion.Platform -ne 'Win32NT' -or ![Environment]::Is64BitProcess) {
    throw 'Run the suite in a 64-bit Windows PowerShell process.'
}
$results = [IO.Directory]::CreateDirectory($ResultsDirectory).FullName
$previousProfile = $env:MANIA_TEST_PROFILE
$env:MANIA_TEST_PROFILE = Join-Path $results 'profile'
$checks = [Collections.Generic.List[object]]::new()

function Invoke-Check([string]$Name, [scriptblock]$Action) {
    Write-Host "`n--- $Name ---"
    $timer = [Diagnostics.Stopwatch]::StartNew()
    $status = 'PASS'
    $detail = ''
    try { & $Action }
    catch {
        $status = 'FAIL'
        $detail = $_.Exception.Message
        Write-Host $detail -ForegroundColor Red
    }
    $checks.Add([pscustomobject]@{ Check = $Name; Status = $status; Seconds = [math]::Round($timer.Elapsed.TotalSeconds, 2); Detail = $detail })
}

function Invoke-Tool([string]$Program, [string[]]$Arguments) {
    & $Program @Arguments
    if ($LASTEXITCODE -ne 0) { throw "$Program exited with code $LASTEXITCODE." }
}

Push-Location (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
try {
    Start-Transcript -LiteralPath (Join-Path $results 'run.log') | Out-Null
    Invoke-Check '.NET regression tests' {
        $trx = Join-Path $results 'trx'
        Invoke-Tool dotnet @('test', 'ManiaMapAnalyzerOverlay.sln', '-c', 'Release', '--nologo', '--logger', 'trx', '--results-directory', $trx)
        $tested = foreach ($file in Get-ChildItem -LiteralPath $trx -Filter '*.trx') {
            [xml]$report = Get-Content -LiteralPath $file.FullName -Raw -Encoding UTF8
            if ([int]$report.TestRun.ResultSummary.Counters.executed -eq 0) { throw "No tests executed in $($file.Name)." }
            [IO.Path]::GetFileNameWithoutExtension(@($report.TestRun.TestDefinitions.UnitTest)[0].storage)
        }
        foreach ($project in Get-ChildItem tests/*/*.Tests.csproj) {
            if ($project.BaseName -notin $tested) { throw "Missing test report for $($project.BaseName)." }
        }
    }
    Invoke-Check 'Widget runtime and local calculators' {
        $files = @(Get-ChildItem tests/Runtime -File | Where-Object { $_.Name -match '\.test\.m?js$' })
        if (!$files.Count) { throw 'No widget runtime tests found.' }
        Invoke-Tool node (@('--test') + $files.FullName)
    }
    Invoke-Check 'Analyzer protocol fixtures' {
        Invoke-Tool node @('assets/analyzer-engines/mania-map-analyser/fixtures/test-harness.mjs')
    }
    Invoke-Check 'Windows build output protection' { & ./tests/Packaging/build-output.test.ps1 }
    Invoke-Check 'Publish and verify Windows executable and embedded updater' {
        & ./scripts/build.ps1 -RuntimeIdentifier win-x64 -OutputDirectory artifacts/windows-regression-payload
    }
    Invoke-Check 'Gameplay snapshot performance' {
        Invoke-Tool dotnet @('run', '-c', 'Release', '--project', 'tests/Performance/OverlayLoad', '--', (Join-Path $results 'overlay-performance.json'))
    }
    Invoke-Check 'Frame comparison detects slowdowns and noisy captures' { & ./tests/Performance/frame-analysis.test.ps1 }
    $checks | Format-Table -Wrap | Out-Host
    $checks | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $results 'summary.json') -Encoding UTF8
}
finally {
    $env:MANIA_TEST_PROFILE = $previousProfile
    Pop-Location
    Stop-Transcript | Out-Null
}
if (@($checks | Where-Object Status -eq 'FAIL').Count) { exit 1 }
exit 0
