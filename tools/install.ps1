# Installs the built plugin into SimHub and restarts SimHub. Run tools\test.ps1 first.
# Installed language files that differ from the project are only replaced with -UpdateLanguages,
# as they may contain your own changes; the replaced files are kept in the folder "backup".
param(
    [string]$SimHubPath = 'C:\Program Files (x86)\SimHub',
    [switch]$UpdateLanguages
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$bin = "$root\src\CarData\bin\Release"
if (-not (Test-Path "$bin\User.CarData.dll")) { throw 'Plugin not built yet. Run tools\test.ps1 first.' }

# A running sim does not prevent the installation; SimHub effects and dashboards only pause during the restart.
$running = '0'
try { $running = (Invoke-WebRequest 'http://localhost:8888/api/GetProperty/DataCorePlugin.GameRunning' -UseBasicParsing -TimeoutSec 5).Content.Trim() } catch { }
if ($running -ne '0') { Write-Host 'Note: a sim is running. SimHub effects and dashboards pause during the restart.' }

$simHub = Get-Process SimHubWPF -ErrorAction SilentlyContinue
if ($simHub) {
    # Close normally (without /F), so that SimHub saves its settings. Needs administrator rights.
    # SimHub sometimes ignores the first request, so ask up to three times, waiting up to 20 seconds each time.
    $close = "for (`$n = 0; `$n -lt 3 -and (Get-Process -Id $($simHub.Id) -ErrorAction SilentlyContinue); `$n++) { taskkill.exe /PID $($simHub.Id); Wait-Process -Id $($simHub.Id) -Timeout 20 -ErrorAction SilentlyContinue }"
    $encoded = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($close))
    Start-Process powershell.exe -ArgumentList "-NoProfile -EncodedCommand $encoded" -Verb RunAs -WindowStyle Hidden -Wait
    if (Get-Process SimHubWPF -ErrorAction SilentlyContinue) { throw 'SimHub could not be closed. Nothing was installed.' }
}

Copy-Item "$bin\User.CarData.dll", "$bin\User.CarData.pdb" $SimHubPath -Force
Write-Host 'Plugin installed.'

foreach ($file in Get-ChildItem "$root\src\CarData\Localization" -Filter 'User.CarData*.resx') {
    $target = "$SimHubPath\Languages\$($file.Name)"
    if ((Test-Path $target) -and (Get-FileHash $target).Hash -ne (Get-FileHash $file.FullName).Hash) {
        if (-not $UpdateLanguages) {
            Write-Warning "$($file.Name) differs from the project and was not replaced. Use -UpdateLanguages to replace it."
            continue
        }
        $backup = "$root\backup\languages-$(Get-Date -Format yyyyMMdd-HHmmss)"
        New-Item -ItemType Directory $backup -Force | Out-Null
        Copy-Item $target $backup
        Write-Host "Previous $($file.Name) saved in $backup"
    }
    Copy-Item $file.FullName $target -Force
}

Start-Process "$SimHubPath\SimHubWPF.exe" -WorkingDirectory $SimHubPath
Write-Host 'SimHub started.'
