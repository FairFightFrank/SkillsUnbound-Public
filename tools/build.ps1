#requires -Version 7.0
param(
    [string]$SteamApps = $env:BAROTRAUMA_STEAMAPPS,
    [switch]$WithTests,
    [string]$QualityRoot
)
$ErrorActionPreference='Stop'
if (!$SteamApps) {throw 'Set BAROTRAUMA_STEAMAPPS or pass -SteamApps.'}
$game=Join-Path $SteamApps 'common/Barotrauma'
$lua=Join-Path $SteamApps 'workshop/content/602960/2559634234'
$root=Split-Path -Parent $PSScriptRoot
$compiler=(dotnet --list-sdks | ForEach-Object {
    if ($_ -match '^(\S+) \[(.+)\]$') { Join-Path $Matches[2] "$($Matches[1])/Roslyn/bincore/csc.dll" }
} | Select-Object -Last 1)
if (!$compiler) {throw 'A .NET SDK is required.'}
foreach($side in 'Client','Server') {
    $main=if ($side -eq 'Client') {'Barotrauma.dll'} else {'DedicatedServer.dll'}
    $dir=Join-Path $root ".work/$side"
    $bin=Join-Path $root "bin/$side"
    [void][IO.Directory]::CreateDirectory($dir)
    [void][IO.Directory]::CreateDirectory($bin)
    $refs=@{}
    foreach($file in Get-ChildItem -LiteralPath $game -Filter '*.dll' -File) {
        if($file.Name -in 'Barotrauma.dll','DedicatedServer.dll'){continue}
        try { [void][Reflection.AssemblyName]::GetAssemblyName($file.FullName) } catch { continue }
        $refs[$file.Name]=$file.FullName
    }
    foreach($file in Get-ChildItem -LiteralPath "$lua/Windows/$side" -Filter '*.dll' -File) {
        $refs[$file.Name]=$file.FullName
    }
    $refs[$main]=Join-Path $lua "Content/Publicized/Windows/$main"
    $argsBase=@('/nologo','/nostdlib+','/target:library','/langversion:12','/deterministic+','/optimize+','/debug-','/warnaserror+',('/define:'+$side.ToUpperInvariant()))
    $argsBase+= $refs.Values | Sort-Object | ForEach-Object {'/reference:"'+$_+'"'}
    $dll=Join-Path $bin 'SkillsUnbound.dll'
    $lines=$argsBase+('/out:"'+$dll+'"')
    $lines+= Get-ChildItem -LiteralPath "$root/CSharp" -File -Filter '*.cs' | Sort-Object Name | ForEach-Object {'"'+$_.FullName+'"'}
    [IO.File]::WriteAllLines("$dir/build.rsp",[string[]]$lines)
    & dotnet $compiler "@$dir/build.rsp"
    if($LASTEXITCODE) { throw "$side build failed" }
    Write-Output "$side compiled"
    if (!$WithTests) {continue}
    # Compile against a temporary reference. The test host loads the actual release DLL.
    [void][Reflection.Assembly]::LoadFrom("$game/Mono.Cecil.dll")
    $module=[Mono.Cecil.ModuleDefinition]::ReadModule($dll)
    try {
        foreach($type in $module.Types) {
            if ($type.Namespace -ne 'SkillsUnbound') {continue}
            $type.IsPublic=$true
            foreach ($member in $type.Methods) {if ($member.IsAssembly) {$member.IsPublic=$true}}
            foreach ($member in $type.Fields) {if ($member.IsAssembly) {$member.IsPublic=$true}}
        }
        $module.Write("$dir/Reference.dll")
    } finally { $module.Dispose() }
    $lines=$argsBase+('/reference:"'+$dir+'/Reference.dll"')+('/out:"'+$dir+'/SkillsTests.dll"')
    $lines+= Get-ChildItem -LiteralPath "$root/tests" -File -Filter '*.cs' | Sort-Object Name | ForEach-Object {'"'+$_.FullName+'"'}
    [IO.File]::WriteAllLines("$dir/test.rsp",[string[]]$lines)
    & dotnet $compiler "@$dir/test.rsp"
    if ($LASTEXITCODE) {throw "$side test build failed"}
}
if ($WithTests) {
    foreach ($side in 'Server','Client') {
        & pwsh -NoProfile -File "$PSScriptRoot/test.ps1" -SteamApps $SteamApps -Side $side -QualityRoot "$QualityRoot"
        if ($LASTEXITCODE) {throw "$side tests failed"}
        if ($QualityRoot) {
            & pwsh -NoProfile -File "$PSScriptRoot/test.ps1" -SteamApps $SteamApps -Side $side -QualityRoot "$QualityRoot" -QualityFirst
            if ($LASTEXITCODE) {throw "$side cold-start tests failed"}
        }
    }
}
