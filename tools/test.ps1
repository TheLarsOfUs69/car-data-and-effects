# Builds the plugin and runs all tests. SimHub is not changed.
# The UI test briefly opens windows and saves screenshots to tests\UiTest\bin\shots.
# With -Only (e.g. -Only LogicTest,UiTest), only these tests run. After all tests have passed, a fingerprint of everything that affects the result is saved in
# bin\tested.txt; -IfChanged skips the tests as long as it is still the same. Used by release.ps1, which then publishes exactly the tested DLL.
param([string]$SimHubPath = 'C:\Program Files (x86)\SimHub', [string]$Only = '', [switch]$IfChanged)

$root = Split-Path $PSScriptRoot
$env:Path = [Environment]::GetEnvironmentVariable('Path', 'Machine') + ';' + [Environment]::GetEnvironmentVariable('Path', 'User')
$stamp = "$root\bin\tested.txt"

# All files known to Git and new ones, except those without an effect on plugin and tests: a file of a new kind counts until it is excluded here.
function Get-SourceFingerprint {
    $without = '^(docs|data|drafts)/|^(?!CHANGELOG)[^/]+\.md$|^\.git|^tools/(install|release|screenshots|gallery|update-data|pack-goveetest)\.ps1$'
    $files = git -C $root -c core.quotepath=off ls-files --cached --others --exclude-standard
    if ($LASTEXITCODE -or -not $files) { return '' }
    $lines = @("SimHub $((Get-Item "$SimHubPath\SimHubWPF.exe" -ErrorAction SilentlyContinue).VersionInfo.FileVersion)")
    foreach ($file in $files | Where-Object { $_ -notmatch $without } | Sort-Object -Unique) {
        $hash = if (Test-Path -LiteralPath "$root\$file") { (Get-FileHash -LiteralPath "$root\$file").Hash } else { 'missing' }
        $lines += "$file $hash"
    }
    $sha = [Security.Cryptography.SHA256]::Create()
    return [BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($lines -join "`n"))).Replace('-', '')
}

function Get-DllFingerprint {
    $dll = @(Get-Item "$root\src\*\bin\Release\User.*.dll" -ErrorAction SilentlyContinue)
    if (-not $dll) { return 'missing' }
    return (($dll | Sort-Object FullName | Get-FileHash).Hash) -join ' '
}

$source = Get-SourceFingerprint
if ($IfChanged -and $source -and (Test-Path $stamp) -and (Get-Content $stamp -Raw).Trim() -eq "$source $(Get-DllFingerprint)") {
    Write-Host 'ALREADY TESTED, nothing has changed since then.' -ForegroundColor Green
    exit 0
}
$all = 'LogicTest', 'FormulaTest', 'ShakeItTest', 'UiTest'
$selected = if ($Only) { @($Only -split '[,\s]+' | Where-Object { $_ }) } else { $all }
$unknown = $selected | Where-Object { $_ -notin $all }
if ($unknown) { Write-Host "Unknown test: $($unknown -join ', '). Available: $($all -join ', ')" -ForegroundColor Red; exit 1 }
# A complete run starts from scratch, also if it is interrupted.
if (-not $Only -and (Test-Path $stamp)) { Remove-Item $stamp }
& "$PSScriptRoot\build.ps1" -SimHubPath $SimHubPath
if ($LASTEXITCODE) { Write-Host 'Build failed.' -ForegroundColor Red; exit 1 }

$failed = @()
foreach ($name in $selected) {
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

if ($failed) {
    if (Test-Path $stamp) { Remove-Item $stamp }
    Write-Host "`nFAILED: $($failed -join ', ')" -ForegroundColor Red
    exit 1
}
if ($Only) { Write-Host "`nPASSED: $($selected -join ', '). Not a complete run." -ForegroundColor Yellow; exit 0 }
# Files changed during the run have not been tested completely.
if ($source -and $source -eq (Get-SourceFingerprint)) {
    New-Item -ItemType Directory "$root\bin" -Force | Out-Null
    [IO.File]::WriteAllText($stamp, "$source $(Get-DllFingerprint)")
}
Write-Host "`nALL TESTS PASSED" -ForegroundColor Green
exit 0
