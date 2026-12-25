# Builds the plugin and runs all tests. SimHub is not changed.
# The UI test briefly opens windows and saves screenshots to tests\UiTest\bin\shots.
param([string]$SimHubPath = 'C:\Program Files (x86)\SimHub')

$root = Split-Path $PSScriptRoot
& "$PSScriptRoot\build.ps1" -SimHubPath $SimHubPath
if ($LASTEXITCODE) { Write-Host 'Build failed.' -ForegroundColor Red; exit 1 }

$failed = @()
foreach ($name in 'LogicTest', 'FormulaTest', 'ShakeItTest', 'UiTest') {
    Write-Host "`n===== $name =====" -ForegroundColor Cyan
    $dir = "$root\tests\$name"
    # The plugin never overwrites existing language files, so remove those of earlier runs.
    foreach ($old in "$dir\bin\Release\net48\Languages", "$dir\bin\shots") {
        if (Test-Path $old) { Remove-Item $old -Recurse -Force }
    }
    $arguments = switch ($name) {
        'FormulaTest' { "$root\src\CarData\Templates", "$dir\reference" }
        'ShakeItTest' { $SimHubPath, "$SimHubPath\PluginsData\Common\ShakeITBassShakersSettingsV2.json" }   # read only
        'UiTest' { "$dir\bin\shots" }
        default { @() }
    }
    dotnet run --project $dir -c Release "-p:SimHubPath=$SimHubPath" -- $arguments
    if ($LASTEXITCODE) { $failed += $name }
}

if ($failed) { Write-Host "`nFAILED: $($failed -join ', ')" -ForegroundColor Red; exit 1 }
Write-Host "`nALL TESTS PASSED" -ForegroundColor Green
exit 0
