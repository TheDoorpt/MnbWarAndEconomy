<#
.SYNOPSIS
Installs the already-built local GABS bridge without copying or linking dependencies.
#>
[CmdletBinding(SupportsShouldProcess = $true)]
param(
    [string] $GameDirectory = $env:BANNERLORD_GAME_DIR,
    [string] $SourceDirectory = (Join-Path $env:LOCALAPPDATA 'WarAndEconomy\tools\Bannerlord.GABS')
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Resolve-BannerlordModules.ps1')
if ([string]::IsNullOrWhiteSpace($GameDirectory)) {
    throw 'BANNERLORD_GAME_DIR is not set.'
}
$GameDirectory = [IO.Path]::GetFullPath($GameDirectory)
$dependencies = @(
    'Bannerlord.Harmony',
    'Bannerlord.ButterLib',
    'Bannerlord.UIExtenderEx',
    'Bannerlord.MBOptionScreen'
)

$buildDirectory = Join-Path $SourceDirectory 'src\Bannerlord.GABS\bin\x64\Beta_Release\net472'
$mainDll = Join-Path $buildDirectory 'Bannerlord.GABS.v1.5.7.dll'
$loaderDll = Join-Path $buildDirectory 'Bannerlord.ModuleLoader.Bannerlord.GABS.dll'
foreach ($file in @($mainDll, $loaderDll, (Join-Path $buildDirectory 'Lib.GAB.dll'), (Join-Path $buildDirectory 'Gabp.Runtime.dll'))) {
    if (-not (Test-Path -LiteralPath $file -PathType Leaf)) {
        throw "Required build artifact not found: $file"
    }
}
[xml] $native = [IO.File]::ReadAllText((Join-Path $GameDirectory 'Modules\Native\SubModule.xml'))
if ($native.Module.Version.value -ne 'v1.5.7') {
    throw 'The local bridge was built only for Bannerlord v1.5.7.'
}
if (Get-Process -Name 'Bannerlord', 'Bannerlord.BLSE.Standalone', 'TaleWorlds.MountAndBlade.Launcher' -ErrorAction SilentlyContinue) {
    throw 'Close Bannerlord and its launcher before installing the bridge.'
}

# The game discovers Workshop modules itself. Extra links cause duplicate module IDs.
$null = @(Resolve-BannerlordModules -GameDirectory $GameDirectory -ModuleIds $dependencies)

$destination = Join-Path $GameDirectory 'Modules\Bannerlord.GABS'
if (Test-Path -LiteralPath $destination) {
    throw "The bridge destination already exists; inspect it before updating: $destination"
}

if ($PSCmdlet.ShouldProcess($destination, 'Install the locally built Bannerlord.GABS module')) {
    $bin = Join-Path $destination 'bin\Win64_Shipping_Client'
    New-Item -ItemType Directory -Path $bin | Out-Null
    Get-ChildItem -LiteralPath $buildDirectory -File |
        Where-Object { $_.Extension -in @('.dll', '.pdb', '.config') } |
        Copy-Item -Destination $bin
    $template = Join-Path $SourceDirectory 'src\Bannerlord.GABS\_Module\SubModule.xml'
    $text = [IO.File]::ReadAllText($template)
    $values = @{
        'moduleid' = 'Bannerlord.GABS'
        'moduleidflat' = 'Bannerlord_GABS'
        'modulename' = 'AI Game Agent Server'
        'moduleurl' = 'https://github.com/bennyz/Bannerlord.GABS'
        'version' = '1.1.0'
        'gameversion' = 'v1.5.7'
        'harmonyversion' = '2.4.2'
        'butterlibversion' = '2.11.0'
        'mcmversion' = '5.12.1'
    }
    foreach ($entry in $values.GetEnumerator()) {
        $text = $text.Replace('$' + $entry.Key + '$', $entry.Value)
    }
    if ($text -match '\$[A-Za-z]+\$') {
        throw 'An unresolved module manifest placeholder remains.'
    }
    [IO.File]::WriteAllText((Join-Path $destination 'SubModule.xml'), $text, [Text.UTF8Encoding]::new($false))
    Write-Output "Installed Bannerlord.GABS for 1.5.7: $destination"
}
