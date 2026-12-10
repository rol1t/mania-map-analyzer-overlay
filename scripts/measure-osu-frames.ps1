[CmdletBinding()]
param(
    [ValidateSet('All','Off1','On1','On2','Off2','Compare')][string]$Phase = 'All',
    [ValidateRange(10,180)][int]$Seconds = 30,
    [string]$Directory,
    [string]$PresentMon
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
if (!$Directory) { $Directory = Join-Path $root ('artifacts/osu-frames/' + (Get-Date -Format 'yyyyMMdd-HHmmss')) }
$output = [IO.Directory]::CreateDirectory($Directory).FullName
Write-Host "Captures: $output"

if ($Phase -ne 'Compare') {
    if (!$PresentMon) {
        $tools = [IO.Directory]::CreateDirectory((Join-Path $root 'artifacts/performance-tools')).FullName
        $PresentMon = Join-Path $tools 'PresentMon-2.6.1-x64.exe'
        if (!(Test-Path -LiteralPath $PresentMon)) {
            Invoke-WebRequest -UseBasicParsing 'https://github.com/GameTechDev/PresentMon/releases/download/v2.6.1/PresentMon-2.6.1-x64.exe' -OutFile $PresentMon
        }
    }
    $PresentMon = (Resolve-Path -LiteralPath $PresentMon).Path
    if ((Get-FileHash $PresentMon -Algorithm SHA256).Hash -ne '809c339627136cb618b1c702a330045614d90bed42a9a4c74f0d817d8142845a') {
        throw 'Expected the official PresentMon 2.6.1 x64 console executable.'
    }
}

function Measure-Phase([string]$Name) {
    $on = $Name.StartsWith('On')
    $condition = if ($on) { 'Open the analyzer and its overlay.' } else { 'Exit the analyzer completely.' }
    if ($Phase -eq 'All') { $null = Read-Host "$Name. $condition Prepare the same replay and press Enter here when ready" }
    $apps = @(Get-Process -Name 'Mania Map Analyzer Overlay' -ErrorAction SilentlyContinue)
    if (($on -and $apps.Count -ne 1) -or (!$on -and $apps.Count -ne 0)) { throw "$Name needs a different app state. $condition" }
    $games = @(Get-Process -Name 'osu!','osu' -ErrorAction SilentlyContinue)
    if ($games.Count -ne 1) { throw 'Start exactly one osu! client.' }
    $game = $games[0]
    $prefix = Join-Path $output $Name
    if (Get-ChildItem -LiteralPath $output -Filter "$Name*.csv") { throw "A capture for $Name already exists. Use a new series directory." }
    $session = 'ManiaFrames-' + [guid]::NewGuid().ToString('N')
    $arguments = "--session_name $session --process_id $($game.Id) --output_file `"$prefix.csv`" --hotkey ALT+SHIFT+F8 --timed $Seconds --terminate_after_timed --no_console_stats --v1_metrics --no_track_input --no_track_gpu --no_track_display"
    $process = Start-Process -FilePath $PresentMon -ArgumentList $arguments -Verb RunAs -WindowStyle Hidden -PassThru
    try {
        Start-Sleep -Milliseconds 700
        if ($process.HasExited) { throw "PresentMon exited before recording (code $($process.ExitCode))." }
        Write-Host "$Name ready. In osu!, play the same replay and press Alt+Shift+F8 at the chosen starting point. Capture stops after $Seconds seconds."
        if (!$process.WaitForExit(($Seconds + 240) * 1000)) { throw 'Timed out waiting for the capture hotkey.' }
        if ($process.ExitCode -ne 0) { throw "PresentMon failed with code $($process.ExitCode)." }
    }
    finally {
        if (!$process.HasExited) {
            Start-Process -FilePath $PresentMon -ArgumentList "--session_name $session --terminate_existing_session" -Verb RunAs -WindowStyle Hidden -Wait
        }
        $process.Dispose()
    }
    $files = @(Get-ChildItem -LiteralPath $output -Filter "$Name*.csv")
    if ($files.Count -ne 1 -or $files[0].Length -eq 0) { throw "$Name did not produce a frame trace." }
    $after = @(Get-Process -Name 'Mania Map Analyzer Overlay' -ErrorAction SilentlyContinue)
    if ($game.HasExited -or ($on -and ($after.Count -ne 1 -or $after[0].Id -ne $apps[0].Id)) -or (!$on -and $after.Count)) {
        throw 'Game or overlay state changed during capture. Repeat in a new series directory.'
    }
    [pscustomobject]@{ Phase=$Name; GameId=$game.Id; GameStartUtc=$game.StartTime.ToUniversalTime().ToString('o'); Seconds=$Seconds; Trace=$files[0].Name } |
        ConvertTo-Json | Set-Content -LiteralPath "$prefix.json" -Encoding UTF8
    Write-Host "$Name saved: $($files[0].Name)"
}

if ($Phase -eq 'All') {
    foreach ($name in 'Off1','On1','On2','Off2') { Measure-Phase $name }
}
elseif ($Phase -ne 'Compare') { Measure-Phase $Phase; return }

& (Join-Path $root 'tests/Performance/compare-frames.ps1') -Directory $output
exit $LASTEXITCODE
