$ErrorActionPreference = 'Stop'
$dir = [IO.Directory]::CreateDirectory((Join-Path ([IO.Path]::GetTempPath()) ('mania-frames-' + [guid]::NewGuid().ToString('N'))))
function Write-Fixture([string]$Phase, [int]$FrameMs) {
    $rows = @('Application,ProcessID,SwapChainAddress,MsBetweenPresents', 'other.exe,99,secondary,100')
    $rows += @("osu!.exe,42,main,$FrameMs") * (1 + [math]::Floor(10000 / $FrameMs))
    [IO.File]::WriteAllLines((Join-Path $dir.FullName "$Phase.csv"), [string[]]$rows)
    @{GameId=42; GameStartUtc='2020-01-01T00:00:00Z'; Seconds=10; Trace="$Phase.csv"} |
        ConvertTo-Json | Set-Content -LiteralPath (Join-Path $dir.FullName "$Phase.json") -Encoding UTF8
}
function Assert-Result([int]$Expected) {
    & (Join-Path $PSScriptRoot 'compare-frames.ps1') -Directory $dir.FullName
    if ($LASTEXITCODE -ne $Expected) { throw "Expected frame comparator status $Expected, got $LASTEXITCODE." }
}
try {
    foreach ($phase in 'Off1','On1','On2','Off2') { Write-Fixture $phase 8 }
    Assert-Result 0
    Write-Fixture 'On1' 10
    Assert-Result 2
    Write-Fixture 'On2' 10
    Assert-Result 1
    [IO.File]::WriteAllText((Join-Path $dir.FullName 'Off1.csv'), 'Application,ProcessID,SwapChainAddress,MsBetweenPresents')
    try {
        & (Join-Path $PSScriptRoot 'compare-frames.ps1') -Directory $dir.FullName
        throw 'An empty frame trace was accepted.'
    } catch {
        if ($_.Exception.Message -notlike 'Missing osu! swap chain*') { throw }
    }
}
finally {
    foreach ($file in $dir.GetFiles()) { $file.Delete() }
    $dir.Delete()
}
