<#
.SYNOPSIS
Starts the project's Bannerlord test installation under GABS without editing game settings.
#>
[CmdletBinding(SupportsShouldProcess = $true)]
param(
    [string] $GameDirectory = $env:BANNERLORD_GAME_DIR,
    [switch] $ValidateOnly
)

$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrWhiteSpace($GameDirectory)) {
    throw 'BANNERLORD_GAME_DIR is not set.'
}
$GameDirectory = [IO.Path]::GetFullPath($GameDirectory)
$nativeManifest = Join-Path $GameDirectory 'Modules\Native\SubModule.xml'
[xml] $native = [IO.File]::ReadAllText($nativeManifest)
if ($native.Module.Version.value -ne 'v1.5.7') {
    throw "This bridge build requires Bannerlord v1.5.7; found $($native.Module.Version.value)."
}

$modules = @(
    'Bannerlord.Harmony',
    'Bannerlord.ButterLib',
    'Bannerlord.UIExtenderEx',
    'Bannerlord.MBOptionScreen',
    'Native',
    'SandBoxCore',
    'CustomBattle',
    'Sandbox',
    'StoryMode',
    'BirthAndDeath',
    'WarAndEconomy',
    'Bannerlord.GABS'
)
foreach ($module in $modules) {
    $manifestPath = Join-Path $GameDirectory "Modules\$module\SubModule.xml"
    if (-not (Test-Path -LiteralPath $manifestPath -PathType Leaf)) {
        throw "Missing module manifest: $manifestPath"
    }
    [xml] $manifest = [IO.File]::ReadAllText($manifestPath)
    if ($manifest.Module.Id.value -ne $module) {
        throw "Unexpected module ID in $manifestPath."
    }
}

$binaryDirectory = Join-Path $GameDirectory 'bin\Win64_Shipping_Client'
$executable = Join-Path $binaryDirectory 'Bannerlord.exe'
if (-not (Test-Path -LiteralPath $executable -PathType Leaf)) {
    throw "Bannerlord executable was not found: $executable"
}
$moduleArgument = '_MODULES_*' + ($modules -join '*') + '*_MODULES_'
if ($ValidateOnly) {
    [pscustomobject] @{
        Executable = $executable
        Modules = $modules
        Arguments = @('/singleplayer', $moduleArgument)
        ChangesGameSettings = $false
    }
    return
}

if ([string]::IsNullOrWhiteSpace($env:GABP_TOKEN) -or
    [string]::IsNullOrWhiteSpace($env:GABP_SERVER_PORT) -or
    [string]::IsNullOrWhiteSpace($env:GABS_GAME_ID)) {
    throw 'Launch this script through the configured GABS MCP server.'
}
if (Get-Process -Name 'Bannerlord', 'Bannerlord.BLSE.Standalone' -ErrorAction SilentlyContinue) {
    throw 'Bannerlord is already running. Connect to it or close it before starting another instance.'
}
if ($PSCmdlet.ShouldProcess($executable, 'Launch Bannerlord with WarAndEconomy and the GABS bridge')) {
    $process = Start-Process -FilePath $executable `
        -ArgumentList @('/singleplayer', $moduleArgument) `
        -WorkingDirectory $binaryDirectory -PassThru -Wait
    exit $process.ExitCode
}
