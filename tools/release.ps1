# Build the mods and publish them as a GitHub release.
#   tools/release.ps1 -Version 0.1.0              build, zip, create release v0.1.0
#   tools/release.ps1 -Version 0.1.0 -NoPublish   only make bin/release/AstarioMods.zip
param(
    [Parameter(Mandatory)][string]$Version,
    [switch]$NoPublish
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$out = Join-Path $root 'bin\release'
$plugins = Join-Path $out 'stage\BepInEx\plugins\AstarioMods'
$zip = Join-Path $out 'AstarioMods.zip'

dotnet build (Join-Path $root 'AstarioMods.sln') -c Release
if ($LASTEXITCODE -ne 0) { throw 'build failed' }

if (Test-Path $out) { Remove-Item $out -Recurse -Force }
New-Item -ItemType Directory -Force $plugins | Out-Null
foreach ($dir in Get-ChildItem (Join-Path $root 'src') -Directory) {
    Copy-Item (Join-Path $dir.FullName "bin\Release\AstarioMods.$($dir.Name).dll") $plugins
}
# tar writes forward slashes in the zip; Windows PowerShell's Compress-Archive doesn't
& "$env:SystemRoot\System32\tar.exe" -a -c -f $zip -C (Join-Path $out 'stage') BepInEx
if ($LASTEXITCODE -ne 0) { throw 'zip failed' }
Write-Host "made $zip"

if ($NoPublish) { return }
if (git -C $root status --porcelain) { throw 'uncommitted changes: commit and push first' }
$head = git -C $root rev-parse HEAD
gh release create "v$Version" $zip --target $head --title "v$Version" --generate-notes
if ($LASTEXITCODE -ne 0) { throw 'release failed' }
