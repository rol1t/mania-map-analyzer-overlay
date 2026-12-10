[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidateSet('win-x64', 'linux-x64', 'osx-arm64', 'osx-x64')]
    [string]$RuntimeIdentifier
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path
$version = (Get-Content -LiteralPath (Join-Path $root 'VERSION') -Raw).Trim()
$artifacts = Join-Path $root 'artifacts'
$work = Join-Path $artifacts "package-check/$RuntimeIdentifier/$([guid]::NewGuid().ToString('N'))"
$unpacked = Join-Path $work 'extracted'
$logs = Join-Path $work 'logs'
$appData = Join-Path $work 'app-data'
New-Item -ItemType Directory -Path $unpacked, $logs | Out-Null
if ($IsMacOS) {
    . (Join-Path $PSScriptRoot 'macos-package-diagnostics.ps1')
}

function Stop-PackageCheckProcess([Diagnostics.Process]$process) {
    try {
        $process.Kill($true)
        [void]$process.WaitForExit(5000)
    }
    catch [InvalidOperationException] {
        if (-not $process.HasExited) { throw }
    }
}

function Invoke-LauncherCheck(
    [string]$launcher, [string]$mode, [string]$directory, [string]$name,
    [string[]]$expectedLogMessages = @(), [switch]$profileWebContent, [switch]$offlineHttp) {
    $checkLogs = Join-Path $logs $name
    New-Item -ItemType Directory -Path $checkLogs | Out-Null
    $stdoutPath = Join-Path $checkLogs 'stdout.txt'
    $samplePath = Join-Path $checkLogs 'memory.json'
    $appLog = Join-Path $directory 'application.log'
    $existingWebContent = @()
    if ($profileWebContent) {
        $existingWebContent = @(Get-MacWebContentProcesses | ForEach-Object pid)
    }
    $start = [Diagnostics.ProcessStartInfo]::new($launcher)
    $start.ArgumentList.Add($mode)
    $start.ArgumentList.Add($directory)
    $start.WorkingDirectory = Split-Path -Parent $launcher
    $start.UseShellExecute = $false
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    if ($offlineHttp) {
        # HTTP clients that honor proxy variables can only reach the local widget server.
        foreach ($variable in 'http_proxy', 'https_proxy', 'all_proxy') {
            $start.Environment[$variable] = 'http://127.0.0.1:1'
            $start.Environment[$variable.ToUpperInvariant()] = 'http://127.0.0.1:1'
        }
        $start.Environment['no_proxy'] = $start.Environment['NO_PROXY'] = '127.0.0.1,localhost,::1'
    }
    $startedAt = [datetime]::UtcNow
    $process = $null
    $completed = $false
    $exitCode = $null
    try {
        $process = [Diagnostics.Process]::Start($start)
        $stderr = $process.StandardError.ReadToEndAsync()
        if ($profileWebContent) {
            $completed = Wait-ProfiledMacLauncher $process $existingWebContent $stdoutPath $samplePath
        }
        else {
            $stdout = $process.StandardOutput.ReadToEndAsync()
            $completed = $process.WaitForExit(90000)
            if (-not $completed) { Stop-PackageCheckProcess $process }
            $stdout.WaitAsync([TimeSpan]::FromSeconds(5)).GetAwaiter().GetResult() | Set-Content -LiteralPath $stdoutPath
        }

        $stderr.WaitAsync([TimeSpan]::FromSeconds(5)).GetAwaiter().GetResult() |
            Set-Content -LiteralPath (Join-Path $checkLogs 'stderr.txt')
        if (-not $completed) { throw "$mode ($name) timed out after 90 seconds." }
        $exitCode = $process.ExitCode
        if ($exitCode -ne 0) { throw "$mode ($name) failed with exit code $exitCode." }
        foreach ($message in $expectedLogMessages) {
            if (-not (Test-Path -LiteralPath $appLog -PathType Leaf) -or
                -not (Select-String -LiteralPath $appLog -SimpleMatch $message -Quiet)) {
                throw "$mode ($name) exited without reporting: $message"
            }
        }
        if ($profileWebContent) {
            $phases = (Get-Content -LiteralPath $samplePath -Raw | ConvertFrom-Json).phase
            if ($phases -notcontains 'before' -or $phases -notcontains 'after') {
                throw 'The macOS desktop check did not report both memory sample points.'
            }
        }
    }
    finally {
        try {
            if ($process -and $process.HasExited) { $exitCode = $process.ExitCode }
            [pscustomobject]@{
                arguments = $mode
                startedAtUtc = $startedAt.ToString('O')
                exitCode = $exitCode
                completedBeforeTimeout = $completed
            } | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $checkLogs 'exit.json')
            if (Test-Path -LiteralPath $appLog -PathType Leaf) {
                Move-Item -LiteralPath $appLog -Destination $checkLogs
            }
            if ($IsMacOS -and $process -and $exitCode -ne 0) {
                try {
                    Save-MacCrashDiagnostics $process.Id $startedAt $checkLogs
                }
                catch {
                    Write-Warning "Could not collect macOS crash diagnostics: $($_.Exception.Message)"
                }
            }
        }
        finally {
            if ($process) { $process.Dispose() }
        }
    }
}

try {
    $archiveBase = Join-Path $artifacts "Mania-Map-Analyzer-Overlay-$version-$RuntimeIdentifier"
    if ($IsWindows -and $RuntimeIdentifier -eq 'win-x64') {
        Expand-Archive -LiteralPath "$archiveBase.zip" -DestinationPath $unpacked
        $launcher = Join-Path $unpacked 'Mania Map Analyzer Overlay.exe'
    }
    elseif ($IsLinux -and $RuntimeIdentifier -eq 'linux-x64') {
        & tar -xzf "$archiveBase.tar.gz" -C $unpacked
        if ($LASTEXITCODE -ne 0) { throw 'Could not extract the Linux package.' }
        $launcher = Join-Path $unpacked 'Mania Map Analyzer Overlay'
    }
    elseif ($IsMacOS -and $RuntimeIdentifier.StartsWith('osx-', [StringComparison]::Ordinal)) {
        & ditto -x -k "$archiveBase.zip" $unpacked
        if ($LASTEXITCODE -ne 0) { throw 'Could not extract the macOS package.' }
        $bundle = Join-Path $unpacked 'Mania Map Analyzer Overlay.app'
        $launcher = Join-Path $bundle 'Contents/MacOS/Mania Map Analyzer Overlay'
        & /usr/bin/sw_vers | Set-Content -LiteralPath (Join-Path $logs 'macos-version.txt')
        & /usr/bin/file -b $launcher | Set-Content -LiteralPath (Join-Path $logs 'launcher-file.txt')
        & codesign --verify --deep --strict $bundle
        if ($LASTEXITCODE -ne 0) { throw 'The macOS bundle signature is invalid.' }
        $architecture = if ($RuntimeIdentifier -eq 'osx-arm64') { 'arm64' } else { 'x86_64' }
        if ((& uname -m) -ne $architecture) { throw "Expected a native $architecture runner." }
        & lipo $launcher -verify_arch $architecture
        if ($LASTEXITCODE -ne 0) { throw "The macOS package has no $architecture executable." }
    }
    else {
        throw "The current operating system cannot test $RuntimeIdentifier."
    }

    $desktopReady = 'Launcher window and WebView loaded successfully.'
    Invoke-LauncherCheck $launcher '--verify-runtime-package' (Join-Path $work 'runtime') 'runtime'
    Invoke-LauncherCheck $launcher '--verify-desktop' $appData 'desktop-cold' $desktopReady -profileWebContent:$IsMacOS -offlineHttp
    if ($IsMacOS) {
        Invoke-LauncherCheck $launcher '--verify-desktop' $appData 'desktop-repeat' $desktopReady

        $corruptedProfile = Join-Path $work 'corrupted-app-data'
        New-Item -ItemType Directory -Path $corruptedProfile | Out-Null
        '{ invalid settings' | Set-Content -LiteralPath (Join-Path $corruptedProfile 'launcher-settings.json')
        Invoke-LauncherCheck $launcher '--verify-desktop' $corruptedProfile 'desktop-corrupt-settings' @(
            'Loading launcher settings', $desktopReady)
    }
    Invoke-LauncherCheck $launcher '--verify-lazer-rating' (Join-Path $work 'rating-app-data') 'lazer-rating' @(
        'Lazer MinaCalc produced', $desktopReady) -offlineHttp
    Write-Output "Verified the $RuntimeIdentifier package, native window, WebView, and play rating."
}
finally {
    Write-Output "Package check logs: $logs"
}
