# Run from a VS 2022 x64 developer PowerShell. No installation or registry writes.
param([Parameter(Mandatory=$true)][string]$Headers,[Parameter(Mandatory=$true)][string]$Destination)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
$include=(Resolve-Path -LiteralPath $Headers).Path
if(!(Test-Path -LiteralPath "$include\vulkan\vk_layer.h")){throw 'Pass the Vulkan-Headers include directory.'}
if(Test-Path -LiteralPath $Destination){throw 'Choose a fresh output directory.'}
$out=(New-Item -ItemType Directory -Path $Destination).FullName
$layer=(New-Item -ItemType Directory -Path "$out\Longshot4x").FullName
$src=(New-Item -ItemType Directory -Path "$out\build").FullName
Get-ChildItem -LiteralPath $root -File |Where-Object Extension -in '.cs','.cmd','.ico','.xaml'|Copy-Item -Destination $src
Copy-Item -LiteralPath "$PSScriptRoot\FrameDeck.json" -Destination $layer
Push-Location $src
try{
    & cl.exe /nologo /std:c++17 /EHsc /MT /O2 /W3 /guard:cf "/I$include" /LD "$PSScriptRoot\layer.cpp" "/Fe:$layer\FrameDeckPresent.dll" /link /DYNAMICBASE /NXCOMPAT
    if($LASTEXITCODE){throw 'Layer compile failed'}
    & cl.exe /nologo /std:c++17 /EHsc /MT /O2 /W3 "/I$include" "$PSScriptRoot\check.cpp"
    if($LASTEXITCODE){throw 'Probe compile failed'}
    $source=Get-Content -LiteralPath .\Longshot.cs -Raw -Encoding UTF8
    foreach($name in 'FrameDeck.json','FrameDeckPresent.dll'){
        $sha=[Security.Cryptography.SHA256]::Create()
        try{$hash=[BitConverter]::ToString($sha.ComputeHash([IO.File]::ReadAllBytes("$layer\$name"))).Replace('-','')}
        finally{$sha.Dispose()}
        $pattern='(MatchFile\(Path\.Combine\(LayerFolder,"'+[Regex]::Escape($name)+'"\),")([A-F0-9]{64})("\);)'
        $match=[regex]::Match($source,$pattern)
        if(!$match.Success){throw 'Missing layer pin'}
        $source=$source.Replace($match.Groups[2].Value,$hash)
    }
    [IO.File]::WriteAllText("$src\Longshot.cs",$source,[Text.UTF8Encoding]::new($true))
    & .\build.cmd test
    if($LASTEXITCODE){throw 'Test suite failed'}
    & .\build.cmd
    if($LASTEXITCODE){throw 'FrameDeck compile failed'}
    Copy-Item -LiteralPath .\FrameDeck.exe -Destination $out
    Write-Host "Created $out\FrameDeck.exe and its pinned Longshot4x layer."
}finally{Pop-Location}
