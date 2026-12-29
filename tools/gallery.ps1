# Creates the gallery "docs\index.html" from the thumbnails of the README and links them to it. A click on a thumbnail then opens the gallery with
# this picture enlarged, as GitHub allows no popups in a README. The gallery is published by GitHub Pages (branch main, folder /docs; public repositories only).
# Every thumbnail in the README: <a href="..."><img src="docs/screenshots/NAME.png" ... alt="TITLE"></a>. Called by screenshots.ps1; needs nothing of this project.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$utf8 = New-Object Text.UTF8Encoding($false)

$remote = git -C $root remote get-url origin
if ($remote -notmatch 'github\.com[:/]([^/]+)/(.+?)(\.git)?/?$') { throw 'No GitHub repository found.' }
$owner = $Matches[1]; $name = $Matches[2]
$page = "https://$($owner.ToLowerInvariant()).github.io/$name/"

$readmePath = "$root\README.md"
$readme = [IO.File]::ReadAllText($readmePath, $utf8)
$pattern = '<a href="[^"]*">(<img src="docs/screenshots/([\w.-]+)\.png"[^>]*? alt="([^"]*)"[^>]*>)</a>'
$pictures = [regex]::Matches($readme, $pattern)
if (-not $pictures.Count) { throw 'The README has no thumbnails.' }
$title = [regex]::Match($readme, '(?m)^# (.+?)\r?$').Groups[1].Value
$title = [Net.WebUtility]::HtmlEncode([Net.WebUtility]::HtmlDecode($title))

$items = foreach ($p in $pictures) {
    $id = $p.Groups[2].Value; $alt = $p.Groups[3].Value
    if (-not (Test-Path "$root\docs\screenshots\$id.png")) { throw "Picture missing: $id.png" }
    "    <a href=""#$id"" id=""thumb-$id""><img src=""screenshots/$id.png"" alt=""$alt""><span>$alt</span></a>"
}

$html = @'
<!DOCTYPE html>
<!-- Created by tools\gallery.ps1, do not edit -->
<html lang="en">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>{title}</title>
<style>
  * { box-sizing: border-box; }
  body { margin: 0; padding: 32px; background: #1e1e1e; color: #eee; font: 15px "Segoe UI", system-ui, sans-serif; }
  h1 { font-size: 22px; font-weight: 600; margin: 0 0 6px; }
  header a { color: #4fb3e8; }
  main { display: grid; grid-template-columns: repeat(auto-fill, minmax(260px, 1fr)); gap: 16px; margin-top: 24px; }
  main a { display: flex; flex-direction: column; gap: 10px; padding: 10px; border: 1px solid #3a3a3a; border-radius: 10px; background: #282828; color: inherit; text-decoration: none; }
  main a:hover, main a:focus-visible { border-color: #4fb3e8; outline: none; }
  main img { width: 100%; height: 180px; object-fit: contain; }
  main span { text-align: center; }
  dialog { border: 0; padding: 0; margin: auto; background: none; color: #eee; max-width: 100vw; max-height: 100vh; }
  dialog::backdrop { background: rgba(0, 0, 0, .85); }
  dialog img { display: block; max-width: calc(100vw - 140px); max-height: calc(100vh - 90px); border-radius: 8px; }
  dialog p { margin: 12px 0 0; text-align: center; }
  dialog button { position: fixed; border: 0; background: none; color: #eee; font-size: 34px; line-height: 1; padding: 14px; cursor: pointer; opacity: .7; }
  dialog button:hover, dialog button:focus-visible { opacity: 1; }
  #prev { left: 8px; top: calc(50% - 31px); } #next { right: 8px; top: calc(50% - 31px); } #close { right: 8px; top: 4px; }
</style>
</head>
<body>
<header><h1>{title}</h1><a href="{repository}">Back to the project on GitHub</a></header>
<main>
{items}
</main>
<dialog id="viewer" aria-label="Enlarged picture">
  <img id="large" alt=""><p id="caption"></p>
  <button id="prev" aria-label="Previous picture">&#8249;</button><button id="next" aria-label="Next picture">&#8250;</button><button id="close" aria-label="Close">&#215;</button>
</dialog>
<script>
  const thumbs = [...document.querySelectorAll('main a')], viewer = document.getElementById('viewer'), large = document.getElementById('large');
  let current = -1;
  function show(index) {
    current = (index + thumbs.length) % thumbs.length;
    const image = thumbs[current].querySelector('img');
    large.src = image.src; large.alt = image.alt;
    document.getElementById('caption').textContent = image.alt;
    history.replaceState(null, '', thumbs[current].hash);
    if (!viewer.open) { viewer.showModal(); }
  }
  // The address of the page may name a picture, as in the links of the README.
  function open() {
    const index = thumbs.findIndex(t => t.hash === location.hash);
    if (index >= 0) { show(index); }
  }
  thumbs.forEach((t, i) => t.addEventListener('click', e => { e.preventDefault(); show(i); }));
  document.getElementById('prev').onclick = () => show(current - 1);
  document.getElementById('next').onclick = () => show(current + 1);
  document.getElementById('close').onclick = () => viewer.close();
  viewer.addEventListener('click', e => { if (e.target === viewer) { viewer.close(); } });
  viewer.addEventListener('close', () => history.replaceState(null, '', location.pathname + location.search));
  document.addEventListener('keydown', e => {
    if (!viewer.open) { return; }
    if (e.key === 'ArrowLeft') { show(current - 1); }
    if (e.key === 'ArrowRight') { show(current + 1); }
  });
  window.addEventListener('hashchange', open);
  open();
</script>
</body>
</html>
'@
$html = $html.Replace('{title}', $title).Replace('{repository}', "https://github.com/$owner/$name").Replace('{items}', ($items -join "`n"))
[IO.File]::WriteAllText("$root\docs\index.html", $html.Replace("`r", '').Replace("`n", "`r`n"), $utf8)
# Without this file, GitHub Pages would run the folder through Jekyll.
[IO.File]::WriteAllText("$root\docs\.nojekyll", '', $utf8)

$linked = [regex]::Replace($readme, $pattern, { param($m) "<a href=""$page#$($m.Groups[2].Value)"">$($m.Groups[1].Value)</a>" })
if ($linked -cne $readme) { [IO.File]::WriteAllText($readmePath, $linked, $utf8) }
Write-Host "Gallery with $($pictures.Count) pictures: docs\index.html, published at $page"
