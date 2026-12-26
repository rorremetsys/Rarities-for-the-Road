param(
    [string]$GameRoot = 'C:\Program Files (x86)\Steam\steamapps\common\RimWorld',
    [string]$WorkshopRoot = 'C:\Program Files (x86)\Steam\steamapps\workshop\content\294100',
    [string]$OutputFile,
    [switch]$Verification,
    [string]$CoreAssembly,
    [string]$AddonAssembly,
    [string]$RaritiesAssembly,
    [ValidateSet('RoadMovie','RoadMovie.RaritiesForTheRoad','RoadMovie.AncientGasStation','RoadMovie.BadTrip','RoadMovie.HitRun')]
    [string]$Module = 'RoadMovie',
    [string]$ProjectRoot = $PSScriptRoot
)
$ErrorActionPreference = 'Stop'
$vfFolders = Join-Path $WorkshopRoot '3014915404/LoadFolders.xml'
if (Test-Path -LiteralPath $vfFolders) {
    $folders = [xml](Get-Content -LiteralPath $vfFolders -Raw)
    if (!$folders.SelectSingleNode('/loadFolders/v1.7/li[text()="1.7"]')) { throw 'Vehicle Framework does not select its 1.7 assemblies.' }
}

$production = Join-Path $ProjectRoot "1.7/Assemblies/$Module.dll"
$name = $Module
$sourceFolder = 'Source'
if ($Verification) {
    $sourceFolder = 'Tests'
    $name += if ($Module -eq 'RoadMovie.HitRun') { '.Tests' } else { '.Verification' }
}
if (!$OutputFile) {
    $OutputFile = switch ($name) {
        'RoadMovie.Verification' { Join-Path $ProjectRoot "Tests/Assemblies/$name.dll" }
        'RoadMovie.HitRun.Tests' { Join-Path $ProjectRoot "Tests/Build/$name.dll" }
        default { Join-Path $ProjectRoot "1.7/Assemblies/$name.dll" }
    }
}

foreach ($compiler in 'Microsoft.CodeAnalysis.dll','Microsoft.CodeAnalysis.CSharp.dll') {
    [void][Reflection.Assembly]::LoadFrom((Join-Path $PSHOME $compiler))
}
$sourceRoot = Join-Path $ProjectRoot $sourceFolder
$sources = @(Get-ChildItem -LiteralPath $sourceRoot -Filter '*.cs' -File -Recurse |
    Where-Object { [IO.Path]::GetRelativePath($sourceRoot, $_.FullName) -notmatch '(^|[\\/])(bin|obj)[\\/]' } |
    Sort-Object FullName)
if (!$sources.Count) { throw "No C# sources in $sourceRoot" }
$parseOptions = [Microsoft.CodeAnalysis.CSharp.CSharpParseOptions]::Default
if ($Module -eq 'RoadMovie.RaritiesForTheRoad' -and !$Verification) {
    $parseOptions = $parseOptions.WithPreprocessorSymbols([string[]]@('RARITIES'))
    $project = [xml](Get-Content -LiteralPath "$sourceRoot/$Module.csproj" -Raw)
    foreach ($link in $project.SelectNodes('/Project/ItemGroup/Compile[@Link]')) {
        $sources += Get-Item -LiteralPath (Join-Path $sourceRoot $link.Include)
    }
}
$trees = [Collections.Generic.List[Microsoft.CodeAnalysis.SyntaxTree]]::new()
foreach ($file in $sources) {
    $trees.Add([Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText(
        [IO.File]::ReadAllText($file.FullName), $parseOptions, $file.FullName, [Text.Encoding]::UTF8))
}

$paths = [Collections.Generic.List[string]]::new()
foreach ($file in Get-ChildItem -LiteralPath $GameRoot -Filter '*.dll') {
    try { $null = [Reflection.AssemblyName]::GetAssemblyName($file.FullName) } catch [BadImageFormatException] { continue }
    $paths.Add($file.FullName)
}
$vf = Join-Path $WorkshopRoot '3014915404/1.7/Assemblies'
foreach ($dll in 'Vehicles','CoreLib','SmashTools','SmashTools.PathFinder') { $paths.Add("$vf/$dll.dll") }
if (Test-Path -LiteralPath "$vf/SmashTools.Rendering.dll") { $paths.Add("$vf/SmashTools.Rendering.dll") }
$paths.Add((Join-Path $WorkshopRoot '2009463077/1.7/Assemblies/0Harmony.dll'))
if ($Module -in 'RoadMovie','RoadMovie.RaritiesForTheRoad') {
    $paths.Add((Join-Path $WorkshopRoot '2023507013/1.7/Assemblies/VEF.dll'))
}
if ($Module -eq 'RoadMovie.BadTrip' -or ($Verification -and $RaritiesAssembly)) {
    if (!$RaritiesAssembly) { $RaritiesAssembly = Join-Path $PSScriptRoot '../RoadMovieRaritiesForTheRoad/1.7/Assemblies/RoadMovie.RaritiesForTheRoad.dll' }
    $paths.Add($RaritiesAssembly)
}
if ($Module -in 'RoadMovie.BadTrip','RoadMovie.RaritiesForTheRoad' -or ($Verification -and $RaritiesAssembly)) { $paths.Add((Join-Path $WorkshopRoot '3070495204/1.7/Assemblies/Motorization.dll')) }
if ($Module -eq 'RoadMovie.AncientGasStation') { $paths.Add((Join-Path $WorkshopRoot '2023507013/1.7/Assemblies/KCSG.dll')) }
if ($Module -in 'RoadMovie.AncientGasStation','RoadMovie.BadTrip') {
    if (!$CoreAssembly) { $CoreAssembly = Join-Path $PSScriptRoot '1.7/Assemblies/RoadMovie.dll' }
    $paths.Add($CoreAssembly)
}
if ($Verification) {
    $target = if ($Module -eq 'RoadMovie' -and $CoreAssembly) { $CoreAssembly }
        elseif ($AddonAssembly) { $AddonAssembly } else { $production }
    $paths.Add($target)
}
$references = [Collections.Generic.List[Microsoft.CodeAnalysis.MetadataReference]]::new()
foreach ($path in $paths) { $references.Add([Microsoft.CodeAnalysis.MetadataReference]::CreateFromFile([IO.Path]::GetFullPath($path))) }
$options = [Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions]::new([Microsoft.CodeAnalysis.OutputKind]::DynamicallyLinkedLibrary)
$options = $options.WithOptimizationLevel([Microsoft.CodeAnalysis.OptimizationLevel]::Release).WithDeterministic($true)
$compilation = [Microsoft.CodeAnalysis.CSharp.CSharpCompilation]::Create($name, $trees, $references, $options)
$output = [IO.Path]::GetFullPath($OutputFile)
[void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($output))
$staged = "$output.$([Guid]::NewGuid()).building"
try {
    $stream = [IO.File]::Open($staged, [IO.FileMode]::CreateNew)
    try { $result = $compilation.Emit($stream) } finally { $stream.Dispose() }
    $result.Diagnostics | Where-Object Severity -in 'Error','Warning' | ForEach-Object ToString
    if (!$result.Success) { throw "$name compilation failed." }
    [IO.File]::Move($staged, $output, $true)
} finally { if ([IO.File]::Exists($staged)) { [IO.File]::Delete($staged) } }
Get-Item -LiteralPath $output | Select-Object FullName,Length,LastWriteTime
