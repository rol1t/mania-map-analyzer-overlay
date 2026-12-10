function Get-MacWebContentProcesses {
    & /bin/ps -ww -U ([Environment]::UserName) -o 'pid=,rss=,comm=' | ForEach-Object {
        if ($_ -match '^\s*(\d+)\s+(\d+)\s+(?:.*/)?com\.apple\.WebKit\.WebContent(?:\.\w+)?\s*$') {
            [pscustomobject]@{ pid = [int]$Matches[1]; rssKiB = [int]$Matches[2] }
        }
    }
}

function Get-MacMemorySample([Diagnostics.Process]$process, [int[]]$existingWebContent, [string]$phase) {
    $appRss = $null
    try {
        $process.Refresh()
        if (-not $process.HasExited) { $appRss = [long]($process.WorkingSet64 / 1KB) }
    }
    catch [InvalidOperationException] {
        if (-not $process.HasExited) { throw }
    }
    # WebKit XPC services are started by launchd. Exclude processes present before this check.
    $webContent = @(Get-MacWebContentProcesses | Where-Object { $_.pid -notin $existingWebContent })
    [pscustomobject]@{
        timeUtc = [datetime]::UtcNow.ToString('O')
        phase = $phase
        appRssKiB = $appRss
        newWebContentRssKiB = [long]($webContent | Measure-Object -Property rssKiB -Sum).Sum
        newWebContent = $webContent
    }
}

function Wait-ProfiledMacLauncher(
    [Diagnostics.Process]$process, [int[]]$existingWebContent, [string]$stdoutPath, [string]$samplePath) {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    $samples = [Collections.Generic.List[object]]::new()
    $lastSample = [long]-1000
    $lineTask = $process.StandardOutput.ReadLineAsync()
    $output = [IO.StreamWriter]::new($stdoutPath)
    try {
        do {
            while ($lineTask.IsCompleted) {
                $line = $lineTask.GetAwaiter().GetResult()
                if ($null -eq $line) { break }
                $output.WriteLine($line)
                if ($line -match '^WebView lifecycle memory: (before|after)$') {
                    $phase = $Matches[1]
                    $samples.Add((Get-MacMemorySample $process $existingWebContent $phase))
                }
                $lineTask = $process.StandardOutput.ReadLineAsync()
            }
            if ($timer.ElapsedMilliseconds - $lastSample -ge 1000) {
                $samples.Add((Get-MacMemorySample $process $existingWebContent 'interval'))
                $lastSample = $timer.ElapsedMilliseconds
            }
            if ($process.HasExited) { break }
            [void]$process.WaitForExit(100)
        } while ($timer.ElapsedMilliseconds -lt 90000)

        return $process.HasExited
    }
    finally {
        $samples.ToArray() | ConvertTo-Json -Depth 4 -AsArray | Set-Content -LiteralPath $samplePath
        if (-not $process.HasExited) { Stop-PackageCheckProcess $process }
        try {
            $line = $lineTask.WaitAsync([TimeSpan]::FromSeconds(5)).GetAwaiter().GetResult()
            if ($null -ne $line) {
                $output.WriteLine($line)
                $output.Write($process.StandardOutput.ReadToEndAsync().WaitAsync([TimeSpan]::FromSeconds(5)).GetAwaiter().GetResult())
            }
        }
        finally {
            $output.Dispose()
        }
    }
}

function Copy-MacCrashReport(
    [IO.FileInfo]$report, [int]$launcherPid, [datetime]$startedAt, [string]$logDirectory) {
    if ($report.LastWriteTimeUtc -lt $startedAt -or $report.Name -notmatch '^Mania[ _-]Map[ _-]Analyzer[ _-]Overlay[._-]') {
        return $false
    }
    $header, $body = (Get-Content -LiteralPath $report.FullName -Raw) -split '\r?\n', 2
    $metadata = ConvertFrom-Json -InputObject $header -AsHashtable
    $crash = ConvertFrom-Json -InputObject $body -AsHashtable
    if ($crash.pid -ne $launcherPid -or $crash.procName -ne 'Mania Map Analyzer Overlay') { return $false }

    foreach ($identifier in 'crashReporterKey', 'deviceIdentifierForVendor', 'serialNumber') {
        [void]$metadata.Remove($identifier)
        [void]$crash.Remove($identifier)
    }
    $destination = Join-Path $logDirectory $report.Name
    $metadata | ConvertTo-Json -Depth 20 -Compress | Set-Content -LiteralPath $destination
    $crash | ConvertTo-Json -Depth 100 | Add-Content -LiteralPath $destination
    return $true
}

function Save-MacCrashDiagnostics([int]$launcherPid, [datetime]$startedAt, [string]$logDirectory) {
    $profile = [Environment]::GetFolderPath([Environment+SpecialFolder]::UserProfile)
    $reportDirectory = Join-Path $profile 'Library/Logs/DiagnosticReports'
    $reportDeadline = [Diagnostics.Stopwatch]::StartNew()
    $captured = $false
    $reportError = $null
    do {
        if (Test-Path -LiteralPath $reportDirectory -PathType Container) {
            foreach ($report in Get-ChildItem -LiteralPath $reportDirectory -File -Filter '*.ips') {
                try {
                    if (Copy-MacCrashReport $report $launcherPid $startedAt $logDirectory) { $captured = $true }
                }
                catch {
                    # ReportCrash can still be writing a report when it first becomes visible.
                    $reportError = "$($report.Name): $($_.Exception.GetType().Name)"
                }
            }
        }
        if (-not $captured) { Start-Sleep -Milliseconds 500 }
    } while (-not $captured -and $reportDeadline.Elapsed.TotalSeconds -lt 12)

    if (-not $captured) {
        $status = "No new .ips report was available for launcher pid $launcherPid."
        if ($reportError) { $status += " Last report read failed: $reportError" }
        $status | Set-Content -LiteralPath (Join-Path $logDirectory 'crash-report-status.txt')
    }

    $predicate = '(process == "Mania Map Analyzer Overlay" AND (messageType == error OR messageType == fault)) OR ' +
        '(process IN {"ReportCrash", "CrashReporterSupportHelper"} AND eventMessage CONTAINS "Mania Map Analyzer Overlay")'
    & /usr/bin/log show --style compact --start $startedAt.ToLocalTime().ToString('yyyy-MM-dd HH:mm:ss') --predicate $predicate 2>&1 |
        Set-Content -LiteralPath (Join-Path $logDirectory 'macos-system.log')
}
