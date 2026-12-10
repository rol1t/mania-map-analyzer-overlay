[CmdletBinding()]
param([Parameter(Mandatory)][string]$Directory)

$ErrorActionPreference = 'Stop'
$culture = [Globalization.CultureInfo]::InvariantCulture
function Get-FrameRun([string]$Phase) {
    $metadata = Get-Content -LiteralPath (Join-Path $Directory "$Phase.json") -Raw -Encoding UTF8 | ConvertFrom-Json
    $file = Join-Path $Directory ([IO.Path]::GetFileName($metadata.Trace))
    $chains = @(Import-Csv -LiteralPath $file | Where-Object { $_.ProcessID -eq $metadata.GameId } |
        Group-Object SwapChainAddress | Sort-Object Count -Descending)
    if (!$chains.Count -or !$chains[0].Name) { throw "Missing osu! swap chain in $Phase." }
    # The first interval starts before the capture. Keep all subsequent long frames.
    [double[]]$ms = @(foreach ($row in ($chains[0].Group | Select-Object -Skip 1)) {
        $value = [double]::Parse($row.MsBetweenPresents, $culture)
        if ($value -le 0 -or [double]::IsNaN($value) -or [double]::IsInfinity($value)) { throw "Invalid frame interval in $Phase." }
        $value
    })
    $duration = ($ms | Measure-Object -Sum).Sum / 1000
    if ($ms.Count -lt 120 -or $duration -lt .9 * $metadata.Seconds -or $duration -gt 1.1 * $metadata.Seconds) {
        throw "$Phase covers $duration seconds and $($ms.Count) frames. Repeat the full capture with osu! in the foreground."
    }
    [Array]::Sort($ms)
    [pscustomobject]@{
        Phase=$Phase; GameId=$metadata.GameId; GameStartUtc=$metadata.GameStartUtc; Seconds=$metadata.Seconds
        Frames=$ms.Count; Duration=$duration; MedianMs=$ms[[math]::Ceiling(.5 * $ms.Count) - 1]
        P95Ms=$ms[[math]::Ceiling(.95 * $ms.Count) - 1]; P99Ms=$ms[[math]::Ceiling(.99 * $ms.Count) - 1]
    }
}

$runs = @(foreach ($name in 'Off1','On1','On2','Off2') { Get-FrameRun $name })
foreach ($field in 'GameId','GameStartUtc','Seconds') {
    if (@($runs | Group-Object $field).Count -ne 1) { throw "The captures differ in $field. Use the same game process and capture duration." }
}
$metrics = foreach ($metric in 'P95Ms','P99Ms') {
    $off = ($runs[0].$metric + $runs[3].$metric) / 2
    $on = ($runs[1].$metric + $runs[2].$metric) / 2
    $limit = if ($metric -eq 'P95Ms') { [math]::Max(.2, .05 * $off) } else { [math]::Max(.5, .10 * $off) }
    $d1 = $runs[1].$metric - $runs[0].$metric
    $d2 = $runs[2].$metric - $runs[3].$metric
    $status = if ([math]::Abs($runs[0].$metric - $runs[3].$metric) -gt $limit -or [math]::Abs($runs[1].$metric - $runs[2].$metric) -gt $limit) {
        'INCONCLUSIVE'
    } elseif ($d1 -gt $limit -and $d2 -gt $limit) { 'REGRESSION' }
    elseif ($d1 -gt $limit -or $d2 -gt $limit) { 'INCONCLUSIVE' }
    else { 'PASS' }
    [pscustomobject]@{ Metric=$metric; OffMs=$off; OnMs=$on; DifferenceMs=$on-$off; ToleranceMs=$limit; Status=$status }
}
$runs | Format-Table Phase,Frames,Duration,MedianMs,P95Ms,P99Ms | Out-Host
$metrics | Format-Table | Out-Host
[pscustomobject]@{ Runs=$runs; Comparison=$metrics } | ConvertTo-Json -Depth 4 |
    Set-Content -LiteralPath (Join-Path $Directory 'comparison.json') -Encoding UTF8
if ('REGRESSION' -in $metrics.Status) { exit 1 }
if ('INCONCLUSIVE' -in $metrics.Status) { exit 2 }
exit 0
