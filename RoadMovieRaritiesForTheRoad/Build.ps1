param(
    [string]$GameRoot = 'C:\Program Files (x86)\Steam\steamapps\common\RimWorld',
    [string]$WorkshopRoot = 'C:\Program Files (x86)\Steam\steamapps\workshop\content\294100',
    [string]$OutputFile,
    [string]$CoreAssembly,
    [string]$AddonAssembly,
    [switch]$Verification
)
$ErrorActionPreference = 'Stop'
# Staged verification runners can keep their own Tests folder under work/.
$directory = [IO.DirectoryInfo]::new($PSScriptRoot)
while ($directory -and !(Test-Path -LiteralPath (Join-Path $directory.FullName 'RoadMovie/Build.ps1'))) {
    $directory = $directory.Parent
}
if (!$directory) { throw 'Build this add-on in the Road Movie source workspace.' }
& (Join-Path $directory.FullName 'RoadMovie/Build.ps1') -Module 'RoadMovie.RaritiesForTheRoad' -ProjectRoot $PSScriptRoot @PSBoundParameters
