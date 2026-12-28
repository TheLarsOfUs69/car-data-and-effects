# Publishes the committed and pushed state as a GitHub release: runs all tests unless exactly this state has already passed them, creates the tag v<version> and
# uploads a ZIP with the plugin. Installed versions update themselves with it: never change the form of the tag, the name of the DLL or its place
# in the ZIP, and never add a second ZIP. The language files are embedded in it, so that unpacking never overwrites edited ones. The version comes from CarData.csproj, the notes from CHANGELOG.md.
param([string]$SimHubPath = 'C:\Program Files (x86)\SimHub')

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
Set-Location $root
$env:Path = [Environment]::GetEnvironmentVariable('Path', 'Machine') + ';' + [Environment]::GetEnvironmentVariable('Path', 'User')

$version = ([xml](Get-Content "$root\src\CarData\CarData.csproj" -Raw)).SelectSingleNode('//Version').InnerText
$tag = "v$version"
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw "Invalid version: $version" }

if (git status --porcelain) { throw 'There are uncommitted changes.' }
$commit = git rev-parse HEAD
$remote = ((git ls-remote origin refs/heads/main) -split '\s')[0]
if ($commit -ne $remote) { throw 'The current commit has not been pushed to main yet.' }
if (git ls-remote --tags origin "refs/tags/$tag") { throw "Version $tag has already been released." }

# Notes: the section of this version in the changelog
$changelog = [IO.File]::ReadAllText("$root\CHANGELOG.md")
$section = [regex]::Match($changelog, '(?ms)^## \[' + [regex]::Escape($version) + '\][^\r\n]*\r?\n(.*?)(?=^## \[|\z)')
if (-not $section.Success) { throw "CHANGELOG.md has no section for $version." }

powershell -NoProfile -ExecutionPolicy Bypass -File "$PSScriptRoot\test.ps1" -SimHubPath $SimHubPath -IfChanged
if ($LASTEXITCODE) { throw 'Tests failed. Nothing was released.' }

$out = "$root\bin\release"
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
New-Item -ItemType Directory "$out\files" | Out-Null
Copy-Item "$root\src\CarData\bin\Release\User.CarData.dll" "$out\files"
# With the name of the plugin, as the ZIP is extracted into the SimHub folder
Copy-Item "$root\LICENSE.md" "$out\files\User.CarData.LICENSE.txt"
$built = (Get-Item "$out\files\User.CarData.dll").VersionInfo.ProductVersion
if ($built -notlike "$version*") { throw "The built DLL has version $built instead of $version." }
$zip = "$out\car-data-and-effects-$version.zip"
Compress-Archive "$out\files\*" $zip
[IO.File]::WriteAllText("$out\notes.md", $section.Groups[1].Value.Trim(), (New-Object Text.UTF8Encoding($false)))

gh release create $tag $zip --target $commit --title "Car Data & Effects $version" --notes-file "$out\notes.md"
if ($LASTEXITCODE) { throw 'The release could not be created.' }
git fetch --quiet --tags origin
Write-Host "Released $tag" -ForegroundColor Green
