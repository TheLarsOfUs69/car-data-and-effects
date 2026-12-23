# Builds the plugin: src\CarData\bin\Release\User.CarData.dll
param([string]$SimHubPath = 'C:\Program Files (x86)\SimHub')

$root = Split-Path $PSScriptRoot
dotnet build "$root\src\CarData\CarData.csproj" -c Release -v minimal "-p:SimHubPath=$SimHubPath"
exit $LASTEXITCODE
