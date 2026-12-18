<#
.SYNOPSIS
Runs isolated script regression tests without launching Bannerlord or changing its installation.
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Resolve-BannerlordModules.ps1')
$startScript = Join-Path $PSScriptRoot 'Start-BannerlordMcp.ps1'
$installScript = Join-Path $PSScriptRoot 'Install-BannerlordMcp.ps1'
$temporaryRoot = Join-Path $env:LOCALAPPDATA ('Temp\opencode\bannerlord-mcp-tests-' + [guid]::NewGuid().ToString('N'))
$game = Join-Path $temporaryRoot 'steamapps\common\Bannerlord'
$workshop = Join-Path $temporaryRoot 'steamapps\workshop\content\261550'
$passed = 0

function Assert-True {
    param([bool] $Condition, [string] $Message)
    if (-not $Condition) {
        throw $Message
    }
}

function Assert-Throws {
    param([scriptblock] $Action, [string] $ExpectedMessage)
    $failure = $null
    try { & $Action | Out-Null } catch { $failure = $_ }
    Assert-True ($null -ne $failure) "Expected failure: $ExpectedMessage"
    Assert-True ($failure.Exception.Message -like "*$ExpectedMessage*") "Unexpected failure: $failure"
}

function New-TestModule {
    param([string] $Directory, [string] $Id)
    New-Item -ItemType Directory -Path $Directory -Force | Out-Null
    [IO.File]::WriteAllText(
        (Join-Path $Directory 'SubModule.xml'),
        "<Module><Id value=`"$Id`" /><Version value=`"v1.5.7`" /></Module>")
}

function Test-Case {
    param([string] $Name, [scriptblock] $Action)
    & $Action
    $script:passed++
    Write-Output "PASS: $Name"
}

# Any accidental process launch is a test failure, including when GABS variables are set.
function Start-Process { throw 'Regression: a test attempted to launch a process.' }

try {
    $dependencies = @(
        'Bannerlord.Harmony', 'Bannerlord.ButterLib',
        'Bannerlord.UIExtenderEx', 'Bannerlord.MBOptionScreen'
    )
    $localModules = @(
        'Native', 'SandBoxCore', 'CustomBattle', 'Sandbox', 'StoryMode',
        'BirthAndDeath', 'WarAndEconomy', 'Bannerlord.GABS'
    )
    foreach ($id in $localModules) {
        New-TestModule (Join-Path $game "Modules\$id") $id
    }
    for ($i = 0; $i -lt $dependencies.Count; $i++) {
        New-TestModule (Join-Path $workshop "$i") $dependencies[$i]
    }
    $binaryDirectory = Join-Path $game 'bin\Win64_Shipping_Client'
    New-Item -ItemType Directory -Path $binaryDirectory -Force | Out-Null
    [IO.File]::WriteAllText((Join-Path $binaryDirectory 'Bannerlord.exe'), 'Not an executable')

    Test-Case 'Workshop dependencies resolve in requested order without local links' {
        $resolved = @(Resolve-BannerlordModules $game $dependencies)
        Assert-True ($resolved.Count -eq 4) 'Expected four dependencies.'
        for ($i = 0; $i -lt $dependencies.Count; $i++) {
            Assert-True ($resolved[$i].Id -eq $dependencies[$i]) 'Module order changed.'
            Assert-True ($resolved[$i].Path -eq (Join-Path $workshop "$i")) 'Wrong Workshop path.'
            Assert-True (-not (Test-Path -LiteralPath (Join-Path $game "Modules\$($dependencies[$i])"))) 'An unwanted local module was created.'
        }
    }

    Test-Case 'ValidateOnly supports mixed local and Workshop modules and never launches' {
        $plan = & $startScript -GameDirectory $game -ValidateOnly
        Assert-True ($plan.ModulePaths.Count -eq 12) 'Expected twelve resolved modules.'
        Assert-True ($plan.Arguments[1] -eq ('_MODULES_*' + (($dependencies + $localModules) -join '*') + '*_MODULES_')) 'Launch arguments changed.'
        Assert-True (-not $plan.ChangesGameSettings -and -not $plan.CreatesModuleLinks) 'Unexpected side effects advertised.'
    }

    Test-Case 'Missing modules fail with a useful message' {
        Assert-Throws { Resolve-BannerlordModules $game @('Missing.Mod') } "Missing module 'Missing.Mod'"
    }

    Test-Case 'Duplicate IDs in Modules and Workshop block launch before starting a process' {
        New-TestModule (Join-Path $game 'Modules\HarmonyDuplicate') 'Bannerlord.Harmony'
        Assert-Throws { & $startScript -GameDirectory $game -ValidateOnly } "Duplicate module 'Bannerlord.Harmony'"
        Remove-Item -LiteralPath (Join-Path $game 'Modules\HarmonyDuplicate') -Recurse
    }

    Test-Case 'Duplicate Workshop IDs are also rejected' {
        New-TestModule (Join-Path $workshop 'duplicate') 'Bannerlord.Harmony'
        Assert-Throws { Resolve-BannerlordModules $game $dependencies } "Duplicate module 'Bannerlord.Harmony'"
        Remove-Item -LiteralPath (Join-Path $workshop 'duplicate') -Recurse
    }

    Test-Case 'A junction to the same Workshop directory is still a duplicate' {
        $link = Join-Path $game 'Modules\HarmonyLink'
        New-Item -ItemType Junction -Path $link -Target (Join-Path $workshop '0') | Out-Null
        try {
            Assert-Throws { & $startScript -GameDirectory $game -ValidateOnly } "Duplicate module 'Bannerlord.Harmony'"
        }
        finally {
            & $env:ComSpec /d /c "rmdir `"$link`""
            if ($LASTEXITCODE -ne 0) {
                throw "Failed to remove test junction: $link"
            }
        }
        Assert-True (Test-Path -LiteralPath (Join-Path $workshop '0\SubModule.xml')) 'Workshop target was removed.'
    }

    Test-Case 'Local-only dependencies are supported without a Workshop directory' {
        $localGame = Join-Path $temporaryRoot 'local-only\common\Bannerlord'
        New-TestModule (Join-Path $localGame 'Modules\Harmony') 'Bannerlord.Harmony'
        $resolved = @(Resolve-BannerlordModules $localGame @('Bannerlord.Harmony'))
        Assert-True ($resolved.Count -eq 1) 'Expected local dependency.'
    }

    # Use dummy build artifacts: installer behavior is tested, not executable binaries.
    $source = Join-Path $temporaryRoot 'bridge-source'
    $build = Join-Path $source 'src\Bannerlord.GABS\bin\x64\Beta_Release\net472'
    New-Item -ItemType Directory -Path $build -Force | Out-Null
    foreach ($name in @('Bannerlord.GABS.v1.5.7.dll', 'Bannerlord.ModuleLoader.Bannerlord.GABS.dll', 'Lib.GAB.dll', 'Gabp.Runtime.dll')) {
        [IO.File]::WriteAllText((Join-Path $build $name), 'Test artifact')
    }
    $template = Join-Path $source 'src\Bannerlord.GABS\_Module'
    New-Item -ItemType Directory -Path $template -Force | Out-Null
    [IO.File]::WriteAllText((Join-Path $template 'SubModule.xml'), '<Module><Id value="$moduleid$" /><Version value="v$version$" /></Module>')

    Test-Case 'Installer still refuses to replace an installed bridge' {
        Assert-Throws { & $installScript -GameDirectory $game -SourceDirectory $source -WhatIf } 'destination already exists'
    }
    Remove-Item -LiteralPath (Join-Path $game 'Modules\Bannerlord.GABS') -Recurse

    Test-Case 'Installer WhatIf creates neither bridge nor dependency links' {
        & $installScript -GameDirectory $game -SourceDirectory $source -WhatIf
        Assert-True (-not (Test-Path -LiteralPath (Join-Path $game 'Modules\Bannerlord.GABS'))) 'WhatIf installed the bridge.'
        foreach ($id in $dependencies) {
            Assert-True (-not (Test-Path -LiteralPath (Join-Path $game "Modules\$id"))) 'WhatIf created a dependency link.'
        }
    }

    Test-Case 'Installer rejects duplicate dependencies before writing files' {
        New-TestModule (Join-Path $game 'Modules\HarmonyDuplicate') 'Bannerlord.Harmony'
        Assert-Throws { & $installScript -GameDirectory $game -SourceDirectory $source } "Duplicate module 'Bannerlord.Harmony'"
        Assert-True (-not (Test-Path -LiteralPath (Join-Path $game 'Modules\Bannerlord.GABS'))) 'Installer wrote files before validation.'
        Remove-Item -LiteralPath (Join-Path $game 'Modules\HarmonyDuplicate') -Recurse
    }

    Test-Case 'Installer writes only the bridge, leaving Workshop manifests unchanged' {
        $before = @(Get-ChildItem -LiteralPath $workshop -Recurse -File | Get-FileHash)
        & $installScript -GameDirectory $game -SourceDirectory $source -Confirm:$false
        Assert-True (Test-Path -LiteralPath (Join-Path $game 'Modules\Bannerlord.GABS\SubModule.xml')) 'Missing installed bridge.'
        foreach ($id in $dependencies) {
            Assert-True (-not (Test-Path -LiteralPath (Join-Path $game "Modules\$id"))) 'Installer created a dependency link.'
        }
        foreach ($file in $before) {
            Assert-True ((Get-FileHash -LiteralPath $file.Path).Hash -eq $file.Hash) 'Workshop manifest changed.'
        }
    }

    Write-Output "Passed: $passed; failed: 0. No game was launched."
}
finally {
    # This GUID-named directory belongs only to this test run.
    if (Test-Path -LiteralPath $temporaryRoot) {
        Remove-Item -LiteralPath $temporaryRoot -Recurse -Force
    }
}
