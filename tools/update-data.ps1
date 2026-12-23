# Copies the current vehicles, engines, classes and settings from SimHub to the folder "data".
# Nothing is changed in SimHub.
param([string]$SimHubPath = 'C:\Program Files (x86)\SimHub')

$ErrorActionPreference = 'Stop'
$data = "$(Split-Path $PSScriptRoot)\data"
$files = @(Get-ChildItem "$SimHubPath\PluginsData\Common" -Filter 'CarData.*.json')
if (-not $files) { throw 'No CarData files found in SimHub.' }

# Check all files first, so that a damaged file never replaces a good copy.
foreach ($file in $files) { Get-Content $file.FullName -Raw -Encoding UTF8 | ConvertFrom-Json | Out-Null }

New-Item -ItemType Directory $data -Force | Out-Null
Get-ChildItem $data -Filter 'CarData.*.json' | Remove-Item
$files | Copy-Item -Destination $data
Write-Host "$($files.Count) files copied to $data"
