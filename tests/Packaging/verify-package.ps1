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

function Invoke-LauncherCheck([string]$launcher, [string]$mode, [string]$directory) {
    $start = [Diagnostics.ProcessStartInfo]::new($launcher)
    $start.ArgumentList.Add($mode)
    $start.ArgumentList.Add($directory)
    $start.WorkingDirectory = Split-Path -Parent $launcher
    $start.UseShellExecute = $false
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    $process = [Diagnostics.Process]::Start($start)
    try {
        $stdout = $process.StandardOutput.ReadToEndAsync()
        $stderr = $process.StandardError.ReadToEndAsync()
        $completed = $process.WaitForExit(90000)
        if (-not $completed) {
            $process.Kill($true)
            [void]$process.WaitForExit(5000)
        }
        $logName = $mode.TrimStart('-')
        $stdout.WaitAsync([TimeSpan]::FromSeconds(5)).GetAwaiter().GetResult() |
            Set-Content -LiteralPath (Join-Path $logs "$logName.stdout.txt")
        $stderr.WaitAsync([TimeSpan]::FromSeconds(5)).GetAwaiter().GetResult() |
            Set-Content -LiteralPath (Join-Path $logs "$logName.stderr.txt")
        if (-not $completed) { throw "$mode timed out after 90 seconds." }
        if ($process.ExitCode -ne 0) { throw "$mode failed with exit code $($process.ExitCode)." }
    }
    finally {
        $process.Dispose()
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

    Invoke-LauncherCheck $launcher '--verify-runtime-package' (Join-Path $work 'runtime')
    Invoke-LauncherCheck $launcher '--verify-desktop' $appData
    $appLog = Join-Path $appData 'application.log'
    if (-not (Test-Path -LiteralPath $appLog -PathType Leaf) -or
        -not (Select-String -LiteralPath $appLog -SimpleMatch 'Launcher window and WebView loaded successfully.' -Quiet)) {
        throw 'The launcher exited without verifying the desktop window and WebView.'
    }
    Write-Output "Verified the $RuntimeIdentifier package, native window, and WebView."
}
finally {
    $appLog = Join-Path $appData 'application.log'
    if (Test-Path -LiteralPath $appLog -PathType Leaf) {
        Copy-Item -LiteralPath $appLog -Destination $logs
    }
    Write-Output "Package check logs: $logs"
}
