param([string]$GameRoot = 'C:\Program Files (x86)\Steam\steamapps\common\RimWorld')
$ErrorActionPreference = 'Stop'
$source = (Resolve-Path -LiteralPath $PSScriptRoot).Path
$target = Join-Path $GameRoot 'Mods\RoadMovieRaritiesForTheRoad'
if (Test-Path -LiteralPath $target) {
    $existing = Get-Item -LiteralPath $target
    if ($existing.LinkType -eq 'Junction' -and $existing.Target -eq $source) { Write-Output "Already connected: $target"; return }
    throw "A different folder already exists at $target. Nothing was overwritten."
}
New-Item -ItemType Junction -Path $target -Target $source | Select-Object FullName,Target
