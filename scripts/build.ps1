[CmdletBinding()]
param(
    [string]$OutputDirectory = "artifacts/payload",
    [string]$RuntimeIdentifier = "win-x64"
)

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot
$versionFile = Join-Path $repoRoot "VERSION"
if (-not (Test-Path -LiteralPath $versionFile)) {
    throw "Canonical VERSION file was not found: $versionFile"
}
$version = (Get-Content -LiteralPath $versionFile -Raw).Trim()
if ([string]::IsNullOrWhiteSpace($version)) {
    throw "Canonical VERSION file is empty: $versionFile"
}
$outputPath = [IO.Path]::GetFullPath((Join-Path $repoRoot $OutputDirectory)).TrimEnd([IO.Path]::DirectorySeparatorChar)
$projectPath = Join-Path $repoRoot "src\Avalonia\ManiaMapAnalyzerOverlay.Avalonia.csproj"
$updaterProjectPath = Join-Path $repoRoot "src\Updater\ManiaMapAnalyzerOverlay.Updater.csproj"
$repoPrefix = [IO.Path]::GetFullPath($repoRoot)
if (-not $repoPrefix.EndsWith([IO.Path]::DirectorySeparatorChar)) {
    $repoPrefix += [IO.Path]::DirectorySeparatorChar
}
$dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue).Source
if (-not $dotnet) {
    $dotnet = Join-Path $env:ProgramFiles 'dotnet\dotnet.exe'
}

if (-not $outputPath.StartsWith($repoPrefix, [StringComparison]::OrdinalIgnoreCase)) {
    throw "Output directory must be inside the repository."
}
if (-not (Test-Path -LiteralPath $projectPath)) {
    throw "Avalonia project was not found: $projectPath"
}
if (-not (Test-Path -LiteralPath $updaterProjectPath)) {
    throw "Updater project was not found: $updaterProjectPath"
}
if (-not (Test-Path -LiteralPath $dotnet)) {
    throw ".NET 10 SDK was not found. Install the version in global.json from https://dotnet.microsoft.com/download/dotnet/10.0"
}

$launcherName = if ($RuntimeIdentifier.StartsWith('win-', [StringComparison]::OrdinalIgnoreCase)) {
    'Mania Map Analyzer Overlay.exe'
} else {
    'Mania Map Analyzer Overlay'
}
function Assert-PayloadDestination {
    $ancestor = [IO.DirectoryInfo]::new($outputPath)
    while ($ancestor -and $ancestor.FullName -ne $repoRoot) {
        if ((Test-Path -LiteralPath $ancestor.FullName) -and
            ((Get-Item -Force -LiteralPath $ancestor.FullName).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw "Build output cannot pass through a link: $($ancestor.FullName)"
        }
        $ancestor = $ancestor.Parent
    }

    if (Test-Path -LiteralPath $outputPath) {
        if (-not (Test-Path -LiteralPath $outputPath -PathType Container)) { throw 'Output must be a directory.' }
        foreach ($entry in Get-ChildItem -LiteralPath $outputPath -Force) {
            if ($entry.Name -ne $launcherName -or $entry.PSIsContainer -or
                ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
                throw "Output contains an unexpected entry: $($entry.FullName). Choose an empty or previous payload directory."
            }
        }
    }
}

function Build-Payload([string]$outputPath) {
    # Build the helper first so its single binary can be embedded in the launcher.
    $updaterOutput = Join-Path $outputPath ".updater-build"
    New-Item -ItemType Directory -Force -Path $updaterOutput | Out-Null
    & $dotnet publish $updaterProjectPath `
        --configuration Release `
        --runtime $RuntimeIdentifier `
        --self-contained true `
        --output $updaterOutput `
        /p:PublishSingleFile=true `
        /p:PublishTrimmed=false `
        --nologo
    if ($LASTEXITCODE -ne 0) { throw "Updater publish failed with exit code $LASTEXITCODE." }
    $updaterName = if ($RuntimeIdentifier.StartsWith('win-', [StringComparison]::OrdinalIgnoreCase)) {
        'Mania Map Analyzer Overlay.Updater.exe'
    } else {
        'Mania Map Analyzer Overlay.Updater'
    }
    $updaterBinary = Join-Path $updaterOutput $updaterName
    if (-not (Test-Path -LiteralPath $updaterBinary)) { throw "Published updater was not found: $updaterBinary" }

    & $dotnet publish $projectPath `
        --configuration Release `
        --runtime $RuntimeIdentifier `
        --self-contained true `
        --output $outputPath `
        /p:PublishSingleFile=true `
        /p:IncludeNativeLibrariesForSelfExtract=true `
        /p:EnableCompressionInSingleFile=true `
        /p:PublishTrimmed=false `
        /p:DebugSymbols=false `
        /p:DebugType=None `
        "/p:EmbeddedUpdaterPath=$updaterBinary" `
        --nologo
    if ($LASTEXITCODE -ne 0) { throw "Avalonia publish failed with exit code $LASTEXITCODE." }
    if ([IO.Path]::GetDirectoryName($updaterOutput) -ne $outputPath) { throw 'Invalid updater staging path.' }
    Remove-Item -LiteralPath $updaterOutput -Recurse -Force

    $launcherPath = Join-Path $outputPath $launcherName
    if (-not (Test-Path -LiteralPath $launcherPath)) { throw "Published launcher was not found: $launcherPath" }
    $payloadEntries = @(Get-ChildItem -LiteralPath $outputPath -Force)
    if ($payloadEntries.Count -ne 1 -or $payloadEntries[0].FullName -ne $launcherPath) {
        throw "Single-file payload must contain only '$launcherName'. Found: $($payloadEntries.Name -join ', ')"
    }

    $verificationRoot = Join-Path ([IO.Path]::GetTempPath()) ('ManiaMapAnalyzerOverlay-PackageCheck-' + [guid]::NewGuid().ToString('N'))
    try {
        $verifyInfo = [Diagnostics.ProcessStartInfo]::new()
        $verifyInfo.FileName = $launcherPath
        $verifyInfo.Arguments = '--verify-runtime-package "' + $verificationRoot + '"'
        $verifyInfo.UseShellExecute = $false
        $verifyInfo.CreateNoWindow = $true
        $verifier = [Diagnostics.Process]::Start($verifyInfo)
        try {
            $verifier.WaitForExit()
            if ($verifier.ExitCode -ne 0) { throw "Single-file runtime verification failed with exit code $($verifier.ExitCode)." }
        }
        finally {
            $verifier.Dispose()
        }
    }
    finally {
        if ([IO.Path]::GetDirectoryName($verificationRoot) -ne [IO.Path]::GetTempPath().TrimEnd([IO.Path]::DirectorySeparatorChar)) {
            throw 'Invalid package verification path.'
        }
        Remove-Item -LiteralPath $verificationRoot -Recurse -Force -ErrorAction SilentlyContinue
    }
}

Assert-PayloadDestination
$stagingParent = [IO.Path]::GetDirectoryName($outputPath)
[IO.Directory]::CreateDirectory($stagingParent) | Out-Null
$stagingPath = Join-Path $stagingParent ('.payload-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $stagingPath -ErrorAction Stop | Out-Null
try {
    Build-Payload $stagingPath
    Assert-PayloadDestination
    [IO.Directory]::CreateDirectory($outputPath) | Out-Null
    $built = Join-Path $stagingPath $launcherName
    $destination = Join-Path $outputPath $launcherName
    if ([IO.File]::Exists($destination)) {
        [IO.File]::Replace($built, $destination, [System.Management.Automation.Language.NullString]::Value)
    } else {
        [IO.File]::Move($built, $destination)
    }
}
finally {
    if ([IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($stagingPath)) -ne $stagingParent) { throw 'Invalid staging path.' }
    Remove-Item -LiteralPath $stagingPath -Recurse -Force
}

Write-Host "Mania Map Analyzer Overlay $version built at: $outputPath"
Write-Host "Launch the executable to open the osu!mania dashboard."
