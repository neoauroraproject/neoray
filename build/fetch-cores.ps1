<#
.SYNOPSIS
  Fetches the cores Neoray ships inside its installer: sing-box, Xray, WinTun and geo data.

.DESCRIPTION
  Writes them to -Out (default dist\cores):

    bin\sing-box.exe, bin\xray.exe, bin\wintun.dll (+ any DLLs sing-box ships with)
    geo\geoip.dat, geo\geosite.dat
    bundle.json   versions, sources and SHA-256 of every file

  On first start the app copies these into %LOCALAPPDATA%\Neoray, so a new install connects without
  downloading anything. Settings > Components still downloads newer cores later (updates only).
  Downloads are cached in -Out; pass -Force to fetch again.

.EXAMPLE
  .\build\fetch-cores.ps1
  .\build\fetch-cores.ps1 -SingBox v1.14.10 -Xray latest -Out dist\release\Neoray\cores
#>
[CmdletBinding()]
param(
    [string]$Out,
    # Same sing-box as the Android build (build/android/build-libbox.ps1).
    [string]$SingBox = "v1.14.10",
    [string]$Xray = "latest",
    [string]$Wintun = "0.14.1",
    [string]$GeoRepo = "Loyalsoldier/v2ray-rules-dat",
    [switch]$Force
)

$ErrorActionPreference = "Stop"
$ProgressPreference = "SilentlyContinue"   # Invoke-WebRequest is ~10x slower with the progress bar
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
$root = Split-Path -Parent $PSScriptRoot
if (-not $Out) { $Out = Join-Path $root "dist\cores" }
$bin   = Join-Path $Out "bin"
$geo   = Join-Path $Out "geo"
$cache = Join-Path $Out ".download"
if ($Force -and (Test-Path $Out)) { Remove-Item $Out -Recurse -Force }
New-Item -ItemType Directory -Force $bin, $geo, $cache | Out-Null

$headers = @{ "User-Agent" = "Neoray-build"; "Accept" = "application/vnd.github+json" }
if ($env:GITHUB_TOKEN) { $headers["Authorization"] = "Bearer $env:GITHUB_TOKEN" }   # CI: avoids the API rate limit

function Get-Release([string]$Repo, [string]$Tag) {
    $url = if ($Tag -eq "latest") { "https://api.github.com/repos/$Repo/releases/latest" }
           else { "https://api.github.com/repos/$Repo/releases/tags/$Tag" }
    Invoke-RestMethod $url -Headers $headers
}

function Save-Url([string]$Url, [string]$Path) {
    if ((Test-Path $Path) -and -not $Force) { return }
    Write-Host "    $Url"
    $tmp = "$Path.part"
    Invoke-WebRequest $Url -OutFile $tmp -Headers @{ "User-Agent" = "Neoray-build" } -UseBasicParsing
    Move-Item $tmp $Path -Force
}

function Expand-Entries([string]$Zip, [string]$Dest, [scriptblock]$Pick) {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $archive = [IO.Compression.ZipFile]::OpenRead($Zip)
    try {
        $hits = @($archive.Entries | Where-Object { $_.Name -and (& $Pick $_) })
        foreach ($e in $hits) {
            [IO.Compression.ZipFileExtensions]::ExtractToFile($e, (Join-Path $Dest $e.Name), $true)
        }
        $hits.Count
    } finally { $archive.Dispose() }
}

$windowsZip = { param($n) $n -match 'windows' -and $n -match 'amd64|64' -and $n -notmatch 'arm|legacy|v7|v8a|386|32' -and $n -like '*.zip' }

# ── sing-box ────────────────────────────────────────────────────────
Write-Host "==> sing-box $SingBox" -ForegroundColor Cyan
$sb = Get-Release "SagerNet/sing-box" $SingBox
$sbAsset = $sb.assets | Where-Object { & $windowsZip $_.name } | Select-Object -First 1
if (-not $sbAsset) { throw "No Windows amd64 zip in sing-box $($sb.tag_name)" }
$sbZip = Join-Path $cache $sbAsset.name
Save-Url $sbAsset.browser_download_url $sbZip
$n = Expand-Entries $sbZip $bin { param($e) $e.Name -eq "sing-box.exe" -or $e.Name -like "*.dll" }
if (-not (Test-Path (Join-Path $bin "sing-box.exe"))) { throw "sing-box.exe not found in $($sbAsset.name)" }

# ── Xray ────────────────────────────────────────────────────────────
Write-Host "==> Xray $Xray" -ForegroundColor Cyan
$xr = Get-Release "XTLS/Xray-core" $Xray
$xrAsset = $xr.assets | Where-Object { $_.name -eq "Xray-windows-64.zip" } | Select-Object -First 1
if (-not $xrAsset) { $xrAsset = $xr.assets | Where-Object { & $windowsZip $_.name } | Select-Object -First 1 }
if (-not $xrAsset) { throw "No Windows 64-bit zip in Xray $($xr.tag_name)" }
$xrZip = Join-Path $cache "xray-$($xr.tag_name).zip"
Save-Url $xrAsset.browser_download_url $xrZip
$null = Expand-Entries $xrZip $bin { param($e) $e.Name -eq "xray.exe" }
if (-not (Test-Path (Join-Path $bin "xray.exe"))) { throw "xray.exe not found in $($xrAsset.name)" }

# ── WinTun (TUN mode), unless sing-box already brought it ───────────
if (-not (Test-Path (Join-Path $bin "wintun.dll"))) {
    Write-Host "==> WinTun $Wintun" -ForegroundColor Cyan
    $wtZip = Join-Path $cache "wintun-$Wintun.zip"
    Save-Url "https://www.wintun.net/builds/wintun-$Wintun.zip" $wtZip
    $null = Expand-Entries $wtZip $bin { param($e) $e.FullName -replace '\\','/' -like "*bin/amd64/wintun.dll" }
    if (-not (Test-Path (Join-Path $bin "wintun.dll"))) { throw "amd64 wintun.dll not found in wintun-$Wintun.zip" }
}

# ── geo data (rolling releases: the tag is recorded) ────────────────
Write-Host "==> geo data from $GeoRepo" -ForegroundColor Cyan
$gr = Get-Release $GeoRepo "latest"
foreach ($f in "geoip.dat", "geosite.dat") {
    $asset = $gr.assets | Where-Object { $_.name -eq $f } | Select-Object -First 1
    if (-not $asset) { throw "$f not in $GeoRepo $($gr.tag_name)" }
    Save-Url $asset.browser_download_url (Join-Path $cache "$($gr.tag_name)-$f")
    Copy-Item (Join-Path $cache "$($gr.tag_name)-$f") (Join-Path $geo $f) -Force
}

# ── manifest ────────────────────────────────────────────────────────
$files = Get-ChildItem $bin, $geo -File | ForEach-Object {
    [ordered]@{
        path   = ($_.FullName.Substring($Out.Length + 1) -replace '\\', '/')
        size   = $_.Length
        sha256 = (Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    }
}
$manifest = [ordered]@{
    singBox = $sb.tag_name
    xray    = $xr.tag_name
    wintun  = $Wintun
    geo     = "$GeoRepo@$($gr.tag_name)"
    files   = @($files)
}
# The app re-copies the bundle when this id changes (a new installer), so it is derived from the contents.
$sha = [Security.Cryptography.SHA256]::Create()
$digest = $sha.ComputeHash([Text.Encoding]::ASCII.GetBytes((($files | ForEach-Object { $_.sha256 }) -join "")))
$manifest.id = (-join ($digest[0..5] | ForEach-Object { $_.ToString("x2") })) + "-" + $sb.tag_name + "-" + $xr.tag_name
$manifest | ConvertTo-Json -Depth 4 | Set-Content (Join-Path $Out "bundle.json") -Encoding utf8

$total = ($files | ForEach-Object { $_.size } | Measure-Object -Sum).Sum / 1MB
Write-Host ("Cores ready in {0}: sing-box {1}, Xray {2}, WinTun {3}, geo {4} ({5:N1} MB)" -f $Out, $sb.tag_name, $xr.tag_name, $Wintun, $gr.tag_name, $total) -ForegroundColor Green
