[CmdletBinding()]
param (
    [Parameter(Mandatory)][ValidatePattern('^[A-Za-z][A-Za-z0-9_.-]*$')][string]$Name,
    [Parameter(Mandatory)][string]$Dll,
    [Parameter(Mandatory)][string]$Game,
    [ValidateSet('Win64_Shipping_Client', 'Gaming.Desktop.x64_Shipping_Client')]
    [string]$BinariesFolder = 'Win64_Shipping_Client'
)

$ErrorActionPreference = 'Stop'

if (-not (Test-Path -LiteralPath $Dll -PathType Leaf)) {
    throw "Built assembly not found: $Dll"
}
if (-not (Test-Path -LiteralPath (Join-Path $Game 'Modules') -PathType Container)) {
    throw "Bannerlord Modules directory not found: $Game"
}

$moduleSource = Join-Path $PSScriptRoot '_Module'
$dist = Join-Path $PSScriptRoot "dist\$Name"
$binDir = Join-Path $dist "bin\$BinariesFolder"
New-Item -ItemType Directory -Path $binDir -Force | Out-Null

# Preserve binaries for other target frameworks when building the solution.
Copy-Item -Path "$moduleSource\*" -Destination $dist -Recurse -Force -Exclude SubModule.xml
Copy-Item -LiteralPath $Dll -Destination $binDir -Force

$pdb = [System.IO.Path]::ChangeExtension($Dll, '.pdb')
if (Test-Path -LiteralPath $pdb -PathType Leaf) {
    Copy-Item -LiteralPath $pdb -Destination $binDir -Force
}

# Expand the same manifest tokens as Bannerlord.BuildResources.
$version = (Get-Item -LiteralPath $Dll).VersionInfo.FileVersion
$manifest = (Get-Content -LiteralPath "$moduleSource\SubModule.xml" -Raw).
    Replace('$moduleid$', $Name).
    Replace('$modulename$', $Name).
    Replace('$version$', $version)
Set-Content -LiteralPath "$dist\SubModule.xml" -Value $manifest -Encoding UTF8

# Install only this module; never launch the game or remove existing game files.
$destination = Join-Path $Game "Modules\$Name"
New-Item -ItemType Directory -Path $destination -Force | Out-Null
Copy-Item -Path "$dist\*" -Destination $destination -Recurse -Force
