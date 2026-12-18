<#
.SYNOPSIS
Resolves required modules from the game and its Steam Workshop without creating links.
#>
function Resolve-BannerlordModules {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string] $GameDirectory,
        [Parameter(Mandatory)][string[]] $ModuleIds
    )

    $GameDirectory = [IO.Path]::GetFullPath($GameDirectory)
    $roots = @(
        (Join-Path $GameDirectory 'Modules'),
        (Join-Path (Split-Path (Split-Path $GameDirectory)) 'workshop\content\261550')
    )
    $found = @{}
    foreach ($root in $roots) {
        if (-not (Test-Path -LiteralPath $root -PathType Container)) {
            continue
        }
        foreach ($directory in Get-ChildItem -LiteralPath $root -Directory) {
            $manifestPath = Join-Path $directory.FullName 'SubModule.xml'
            if (-not (Test-Path -LiteralPath $manifestPath -PathType Leaf)) {
                continue
            }
            [xml] $manifest = [IO.File]::ReadAllText($manifestPath)
            $id = [string] $manifest.Module.Id.value
            if ($id -notin $ModuleIds) {
                continue
            }
            if ($found.ContainsKey($id)) {
                throw "Duplicate module '$id': '$($found[$id].Path)' and '$($directory.FullName)'. Keep only one installation; do not link Workshop modules into Modules."
            }
            $found[$id] = [pscustomobject] @{
                Id = $id
                Version = [string] $manifest.Module.Version.value
                Path = $directory.FullName
            }
        }
    }

    foreach ($id in $ModuleIds) {
        if (-not $found.ContainsKey($id)) {
            throw "Missing module '$id'. Checked: $($roots -join ', '). Install the dependency once, in Modules or Steam Workshop."
        }
        $found[$id]
    }
}
