param(
    [string]$GameRoot = 'C:\Program Files (x86)\Steam\steamapps\common\RimWorld',
    [string]$WorkshopRoot = 'C:\Program Files (x86)\Steam\steamapps\workshop\content\294100',
    [string]$CombatExtendedAssembly = $env:CE_ASSEMBLY,
    [string]$DotNet
)
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path -LiteralPath "$PSScriptRoot/../..").Path
if (!$DotNet) {
    $localSdk = Join-Path $env:LOCALAPPDATA 'RoadMovieDev/dotnet/dotnet.exe'
    $DotNet = if (Test-Path -LiteralPath $localSdk) { $localSdk } else { 'dotnet' }
}
$settings = @(
    "-p:GameRoot=$GameRoot"
    "-p:WorkshopRoot=$WorkshopRoot"
    "-p:VehicleAssemblies=$WorkshopRoot/3014915404/1.7/Assemblies"
    "-p:HarmonyAssembly=$WorkshopRoot/2009463077/1.7/Assemblies/0Harmony.dll"
    "-p:MotorizationAssembly=$WorkshopRoot/3070495204/1.7/Assemblies/Motorization.dll"
)
$projects = @(
    'Buggy-Trailers-Graphics-Editable/Source/TrailerRendering/TrailerRendering.csproj'
    'Ashigaru-Graphics-Editable/Source/Chassis/AshigaruChassis.csproj'
    'Quadro-Graphics-Editable/Source/Weapons/Quadro.csproj'
)
if ($CombatExtendedAssembly) {
    $ce = (Resolve-Path -LiteralPath $CombatExtendedAssembly).Path
    $settings += "-p:CE_ASSEMBLY=$ce"
    $projects += 'Quadro-Graphics-Editable/Source/CombatExtended/QuadroCE.csproj'
}
foreach ($project in $projects) {
    & $DotNet build (Join-Path $repo $project) -c Release --nologo @settings
    if ($LASTEXITCODE) { throw "Build failed for $project" }
}
