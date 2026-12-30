#requires -Version 7.0
param(
    [Parameter(Mandatory)][string]$SteamApps,
    [ValidateSet('Client','Server')][string]$Side,
    [string]$QualityRoot,
    [switch]$QualityFirst
)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$game=Join-Path $SteamApps 'common/Barotrauma'
$lua=Join-Path $SteamApps "workshop/content/602960/2559634234/Windows/$Side"
$main=if($Side -eq 'Client'){'Barotrauma.dll'}else{'DedicatedServer.dll'}
if($QualityRoot){$QualityRoot=(Resolve-Path -LiteralPath $QualityRoot).Path}
Set-Location -LiteralPath "$root/.work/$Side"
[Environment]::CurrentDirectory=(Get-Location).Path
foreach ($file in $main,'BarotraumaCore.dll','Farseer.NetStandard.dll','XNATypes.dll','0Harmony.dll','MonoMod.Utils.dll'){
    [void][Reflection.Assembly]::LoadFrom("$game/$file")
}
foreach ($file in 'MoonSharp.Interpreter.dll',"LuaCsForBarotraumaPlugin$Side.dll"){
    [void][Reflection.Assembly]::LoadFrom("$lua/$file")
}
if($QualityFirst -and !$QualityRoot){throw 'Supply -QualityRoot when testing QU first.'}
if($QualityRoot) {
    $ref="bin/$Side/QualityUnbound.dll"
    $version=([xml](Get-Content -LiteralPath "$QualityRoot/filelist.xml" -Raw)).contentpackage.modversion
    if($version -notmatch '^\d+\.\d+\.\d+$'){throw 'Invalid Quality Unbound version.'}
    # Match the release DLL to the compiler output from the local source build.
    $expected=(Get-FileHash -LiteralPath "$QualityRoot/.work/build/$Side/QualityUnbound.dll").Hash
    if ((Get-FileHash -LiteralPath "$QualityRoot/$ref").Hash -ne $expected) {throw "Quality Unbound $version binary hash mismatch"}
    [void][Reflection.Assembly]::LoadFrom("$QualityRoot/$ref")
}
[void][Reflection.Assembly]::LoadFrom("$root/bin/$Side/SkillsUnbound.dll")
$tests=[Reflection.Assembly]::LoadFrom("$root/.work/$Side/SkillsTests.dll")
try {
    $tests.GetType('Tests').GetMethod('Run').Invoke($null,@([string]$game,[string]$root,[bool]$QualityRoot,[bool]$QualityFirst))
} catch {
    $err=$_.Exception
    while ($err.InnerException) {$err=$err.InnerException}
    Write-Output ($err.ToString())
    exit 1
}
