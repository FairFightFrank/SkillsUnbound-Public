#requires -Version 7.0
param([string]$InstallToGame)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$release='SkillsUnbound'
$dev='SkillsUnboundDev'
$files=@(
    'bin/Client/SkillsUnbound.dll','bin/Server/SkillsUnbound.dll',
    'Config/SettingsShared.xml','Content/Texts/English.xml',
    'LICENSE','ModConfig.xml','filelist.xml'
)
$version=([xml][IO.File]::ReadAllText("$root/filelist.xml")).contentpackage.modversion
if ($version -notmatch '^\d+\.\d+\.\d+$') {throw 'Invalid version'}
$stage=Join-Path $root 'dist'
function Assert-PackageContents([string]$Folder) {
    $tree=@(Get-ChildItem -LiteralPath $Folder -Recurse -Force -File | ForEach-Object { [IO.Path]::GetRelativePath($Folder,$_.FullName).Replace('\','/') })
    if (Compare-Object $files $tree -CaseSensitive) {throw "Unexpected package inventory in $Folder"}
    foreach($name in $files) {
        $path=Join-Path $Folder $name
        $bytes=[IO.File]::ReadAllBytes($path)
        $search=@([Text.Encoding]::UTF8.GetString($bytes),[Text.Encoding]::Unicode.GetString($bytes),[Text.Encoding]::Unicode.GetString($bytes,1,$bytes.Length-1))
        foreach($text in $search){
            if ($text.Replace('\','/') -match '(?i)[A-Z]:/|/(?:home|Users)/|\.pdb\b|\.cs\b|\.git/|(?:SkillsTests|OneDrive)\b|[\w.-]+@[\w.-]+\.[a-z]{2,}') {
                throw "Private or development metadata in $name"
            }
            if ($env:USERNAME.Length -ge 4 -and $text.Contains($env:USERNAME,[StringComparison]::OrdinalIgnoreCase)) {throw "User name in $name"}
        }
        if ($name.EndsWith('.xml')) { [void]([xml][IO.File]::ReadAllText($path)) }
        if ($name.EndsWith('.dll')) {
            $assembly=[Reflection.AssemblyName]::GetAssemblyName($path)
            if ($assembly.Name -ne 'SkillsUnbound' -or $assembly.Version.ToString(3) -ne $version) {throw 'DLL version mismatch'}
        }
    }
    $xml=([xml][IO.File]::ReadAllText("$Folder/filelist.xml")).contentpackage
    $config=([xml][IO.File]::ReadAllText("$Folder/ModConfig.xml")).ModConfig
    if (@($xml.Dependency).Count -ne 1 -or $xml.Dependency.identifier -ne 'luacs' -or $xml.steamworkshopid) {throw 'Unexpected dependency or Workshop ID'}
    if (@($config.Assembly).Count -ne 2 -or @($config.Assembly | Where-Object IsScript -ne 'false').Count) {throw 'Expected precompiled assemblies'}
    $labels=([xml][IO.File]::ReadAllText("$Folder/Content/Texts/English.xml")).infotexts
    $menu=([xml][IO.File]::ReadAllText("$Folder/Config/SettingsShared.xml")).Configuration.Settings.Setting
    if (@($menu).Count -ne 14) {throw 'Invalid menu'}
    foreach($entry in $menu) {
        $key=$xml.name.Replace(' ','_x0020_')+'.'+$entry.Name
        foreach($suffix in 'DisplayName','Tooltip','DisplayCategory') {
            if (!$labels.SelectSingleNode("$key.$suffix")) {throw "Missing $key.$suffix"}
        }
    }
}
foreach($package in $release,$dev) {
    $folder=Join-Path $stage $package
    foreach($name in $files) {
        $target=Join-Path $folder $name
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target))
        if ($package -eq $dev -and $name -in 'filelist.xml','Content/Texts/English.xml') {
            $text=[IO.File]::ReadAllText("$root/$name").Replace('Skills_x0020_Unbound.','Skills_x0020_Unbound_x0020_Dev.').Replace('Skills Unbound','Skills Unbound Dev').Replace('Data/Mods/SkillsUnbound/','Data/Mods/SkillsUnboundDev/')
            [IO.File]::WriteAllText($target,$text)
        } else {Copy-Item -LiteralPath "$root/$name" -Destination $target -Force}
    }
    Assert-PackageContents $folder
    Write-Output "$package $version validated with $($files.Count) files"
}
$zip=Join-Path $stage "SkillsUnbound-$version.zip"
$archive=[IO.Compression.ZipFile]::Open($zip,[IO.Compression.ZipArchiveMode]::Update)
try {
    foreach($old in @($archive.Entries)) {$old.Delete()}
    foreach($name in $files) {
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,"$stage/$release/$name","$release/$name")
    }
} finally { $archive.Dispose() }
if (!$InstallToGame) {return}
$game=(Resolve-Path -LiteralPath $InstallToGame).Path
if (!(Test-Path -LiteralPath "$game/Barotrauma.dll") -or !(Test-Path -LiteralPath "$game/DedicatedServer.dll")) {throw 'Invalid game directory'}
$local=Join-Path $game 'LocalMods'
foreach($package in $dev,$release) {
    $target=Join-Path $local $package
    if (Test-Path -LiteralPath $target) {
        if ((Get-Item -LiteralPath $target -Force).LinkType) {throw "Unexpected linked folder $target"}
        Assert-PackageContents $target
        foreach($name in $files){
            if ((Get-FileHash -LiteralPath "$target/$name").Hash -ne (Get-FileHash -LiteralPath "$stage/$package/$name").Hash) {
                throw "Existing $package differs. Preserve the old copy before replacing it."
            }
        }
    }
}
foreach($package in $dev,$release) {
    $target=Join-Path $local $package
    if (!(Test-Path -LiteralPath $target)) {Copy-Item -LiteralPath "$stage/$package" -Destination $target -Recurse}
    Assert-PackageContents $target
    foreach($name in $files) {
        if ((Get-FileHash -LiteralPath "$target/$name").Hash -ne (Get-FileHash -LiteralPath "$stage/$package/$name").Hash) {throw "Copy verification failed for $name"}
    }
    Write-Output "Verified $target"
}
