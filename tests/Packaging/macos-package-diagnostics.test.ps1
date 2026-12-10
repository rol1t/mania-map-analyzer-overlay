$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'macos-package-diagnostics.ps1')

$fixture = New-Item -ItemType Directory -Path (
    Join-Path ([IO.Path]::GetTempPath()) "mania-ips-test-$([guid]::NewGuid().ToString('N'))")
try {
    $output = New-Item -ItemType Directory -Path (Join-Path $fixture.FullName 'logs')
    $now = [datetime]::UtcNow
    $startedAt = $now.AddSeconds(-5)
    $header = '{"app_name":"Mania Map Analyzer Overlay","bug_type":"309","deviceIdentifierForVendor":"fixture-vendor"}'
    $body = '{"pid":123,"procName":"Mania Map Analyzer Overlay","crashReporterKey":"fixture-machine","exception":{"signal":"SIGILL"}}'
    $files = @{
        'Mania Map Analyzer Overlay-new.ips' = $body
        'Mania Map Analyzer Overlay-old.ips' = $body
        'Mania Map Analyzer Overlay-other-pid.ips' = $body.Replace('"pid":123', '"pid":321')
        'WindowServer-new.ips' = $body
    }
    foreach ($name in $files.Keys) {
        $path = Join-Path $fixture.FullName $name
        $header, $files[$name] | Set-Content -LiteralPath $path
        $report = Get-Item -LiteralPath $path
        $report.LastWriteTimeUtc = if ($name.EndsWith('-old.ips')) { $startedAt.AddSeconds(-1) } else { $now }
        if ((Copy-MacCrashReport $report 123 $startedAt $output.FullName) -ne ($name -eq 'Mania Map Analyzer Overlay-new.ips')) {
            throw "Incorrect report selection for $name."
        }
    }

    $collected = @(Get-ChildItem -LiteralPath $output.FullName -File)
    if ($collected.Count -ne 1) { throw 'Expected one diagnostic report for the current launcher process.' }
    $reportHeader, $reportBody = (Get-Content -LiteralPath $collected[0].FullName -Raw) -split '\r?\n', 2
    $metadata = $reportHeader | ConvertFrom-Json -AsHashtable
    $crash = $reportBody | ConvertFrom-Json -AsHashtable
    if ($metadata.bug_type -ne '309' -or $crash.exception.signal -ne 'SIGILL' -or
        $metadata.Contains('deviceIdentifierForVendor') -or $crash.Contains('crashReporterKey')) {
        throw 'Crash diagnostics must keep the crash signature and omit persistent identifiers.'
    }
    Write-Output 'macOS crash report selection and diagnostic redaction passed.'
}
finally {
    if ($output) {
        $output.EnumerateFiles() | ForEach-Object { $_.Delete() }
        $output.Delete()
    }
    $fixture.EnumerateFiles() | ForEach-Object { $_.Delete() }
    $fixture.Delete()
}
