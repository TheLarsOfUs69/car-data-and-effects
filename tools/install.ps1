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
    Start-Process taskkill.exe -ArgumentList "/PID $($simHub.Id)" -Verb RunAs -WindowStyle Hidden -Wait
    for ($i = 0; $i -lt 20 -and (Get-Process SimHubWPF -ErrorAction SilentlyContinue); $i++) { Start-Sleep 1 }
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
