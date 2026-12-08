$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$fixture = Join-Path $root ('artifacts/output-protection-' + [guid]::NewGuid().ToString('N'))
$artifacts = [IO.Path]::GetFullPath((Join-Path $root 'artifacts'))
try {
    foreach ($dir in 'scripts','src/Avalonia','src/Updater') {
        [IO.Directory]::CreateDirectory((Join-Path $fixture $dir)) | Out-Null
    }
    Copy-Item -LiteralPath (Join-Path $root 'scripts/build.ps1') -Destination (Join-Path $fixture 'scripts')
    foreach ($file in 'src/Avalonia/ManiaMapAnalyzerOverlay.Avalonia.csproj','src/Updater/ManiaMapAnalyzerOverlay.Updater.csproj','src/.keep') {
        Set-Content -LiteralPath (Join-Path $fixture $file) -Value 'user content'
    }
    Set-Content -LiteralPath (Join-Path $fixture 'VERSION') -Value '1.0.0'
    try {
        & (Join-Path $fixture 'scripts/build.ps1') -OutputDirectory src
        throw 'Build accepted a non-payload directory.'
    }
    catch {
        if ($_.Exception.Message -notlike 'Output contains an unexpected entry:*') { throw }
    }
    if ((Get-Content -LiteralPath (Join-Path $fixture 'src/.keep')) -ne 'user content') { throw 'Existing source was modified.' }
}
finally {
    if ([IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($fixture)) -ne $artifacts) { throw 'Invalid test directory.' }
    Remove-Item -LiteralPath $fixture -Recurse -Force
}
