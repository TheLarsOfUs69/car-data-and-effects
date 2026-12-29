# Creates the pictures of the README in "docs\screenshots" with the current data from SimHub (read only). Run tools\test.ps1 first.
# Only needed before an upload, see AGENTS.md.
param([string]$SimHubPath = 'C:\Program Files (x86)\SimHub')

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
if (-not (Test-Path "$root\src\CarData\bin\Release\User.CarData.dll")) { throw 'Plugin not built yet. Run tools\test.ps1 first.' }
$out = "$root\docs\screenshots"
New-Item -ItemType Directory $out -Force | Out-Null
dotnet run --project "$root\tests\UiTest" -c Release "-p:SimHubPath=$SimHubPath" -- --screenshots "$SimHubPath\PluginsData\Common" $out
if ($LASTEXITCODE) { throw 'The pictures could not be created.' }
Write-Host "Pictures saved in $out"
& "$PSScriptRoot\gallery.ps1"
