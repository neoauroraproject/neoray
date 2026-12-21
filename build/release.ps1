<#
.SYNOPSIS
  Builds a signed Neoray release: self-contained publish -> sign binaries -> NSIS installer -> sign installer.

.DESCRIPTION
  Signing is configured with environment variables (never commit certificates or passwords):

    NEORAY_SIGN_THUMBPRINT   SHA-1 thumbprint of a code-signing cert in CurrentUser\My or LocalMachine\My.
                             Use this for EV / OV certificates on a USB token or cloud HSM (the token's
                             CSP prompts for the PIN).
      - or -
    NEORAY_SIGN_PFX          Path to a .pfx file
    NEORAY_SIGN_PFX_PASSWORD Its password

    NEORAY_SIGN_TIMESTAMP    RFC 3161 timestamp URL (default http://timestamp.digicert.com)

  Without any of these the build still runs but is unsigned (SmartScreen will warn), unless
  -RequireSigning is given, which turns that into an error (use it on release machines / CI).

.EXAMPLE
  .\build\release.ps1 -Version 0.2.0 -RequireSigning
#>
[CmdletBinding()]
param(
    [string]$Version,
    [string]$Runtime = "win-x64",
    [switch]$RequireSigning,
    [switch]$SkipInstaller
)

$ErrorActionPreference = "Stop"
$root    = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root "src\Neoray.App\Neoray.App.csproj"
$out     = Join-Path $root "dist\release"
$publish = Join-Path $out "Neoray"

if (-not $Version) {
    $Version = ([xml](Get-Content $project -Raw)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
}
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "Version must look like 1.2.3 (got '$Version')" }

# ── tools ────────────────────────────────────────────────────────────
function Find-SignTool {
    $kits = "${env:ProgramFiles(x86)}\Windows Kits\10\bin"
    $hit = Get-ChildItem $kits -Directory -Filter "10.*" -ErrorAction SilentlyContinue |
        Sort-Object { [version]$_.Name } -Descending |
        ForEach-Object { Join-Path $_.FullName "x64\signtool.exe" } |
        Where-Object { Test-Path $_ } | Select-Object -First 1
    if (-not $hit) { throw "signtool.exe not found. Install the Windows 10/11 SDK (Signing Tools)." }
    $hit
}
function Find-MakeNsis {
    foreach ($p in @("${env:ProgramFiles(x86)}\NSIS\makensis.exe", "$env:ProgramFiles\NSIS\makensis.exe")) {
        if (Test-Path $p) { return $p }
    }
    $cmd = Get-Command makensis -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    throw "makensis.exe not found. Install NSIS 3.08 or later."
}

# ── signing setup ────────────────────────────────────────────────────
$timestamp = if ($env:NEORAY_SIGN_TIMESTAMP) { $env:NEORAY_SIGN_TIMESTAMP } else { "http://timestamp.digicert.com" }
$signArgs = $null
if ($env:NEORAY_SIGN_THUMBPRINT) {
    $signArgs = @("/sha1", $env:NEORAY_SIGN_THUMBPRINT)
} elseif ($env:NEORAY_SIGN_PFX) {
    if (-not (Test-Path $env:NEORAY_SIGN_PFX)) { throw "NEORAY_SIGN_PFX not found: $env:NEORAY_SIGN_PFX" }
    $signArgs = @("/f", $env:NEORAY_SIGN_PFX)
    if ($env:NEORAY_SIGN_PFX_PASSWORD) { $signArgs += @("/p", $env:NEORAY_SIGN_PFX_PASSWORD) }
}
if (-not $signArgs) {
    if ($RequireSigning) { throw "No signing certificate configured (see NEORAY_SIGN_* in this script's help)." }
    Write-Warning "No signing certificate configured: building UNSIGNED. SmartScreen will warn users."
}
$signtool = if ($signArgs) { Find-SignTool } else { $null }

function Invoke-Sign([string[]]$Files) {
    if (-not $signArgs -or -not $Files) { return }
    # Retry: public timestamp servers occasionally refuse a request.
    for ($i = 1; $i -le 3; $i++) {
        & $signtool sign /fd sha256 /tr $timestamp /td sha256 /d "Neoray" @signArgs @Files
        if ($LASTEXITCODE -eq 0) { break }
        if ($i -eq 3) { throw "signtool failed ($LASTEXITCODE)" }
        Start-Sleep -Seconds (5 * $i)
    }
    & $signtool verify /pa /q @Files
    if ($LASTEXITCODE -ne 0) { throw "Signature verification failed" }
}

# ── 1. publish ───────────────────────────────────────────────────────
Write-Host "==> Publishing Neoray $Version ($Runtime)" -ForegroundColor Cyan
if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }
dotnet publish $project -c Release -r $Runtime --self-contained true `
    -p:Version=$Version -p:PublishReadyToRun=true -p:DebugType=none -p:DebugSymbols=false `
    -o $publish
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed" }

# ── 1b. bundle the cores (sing-box, Xray, WinTun, geo) so a new install downloads nothing ──
Write-Host "==> Bundling cores" -ForegroundColor Cyan
& (Join-Path $PSScriptRoot "fetch-cores.ps1") -Out (Join-Path $root "dist\cores")
Copy-Item (Join-Path $root "dist\cores") (Join-Path $publish "cores") -Recurse -Force
Remove-Item (Join-Path $publish "cores\.download") -Recurse -Force -ErrorAction SilentlyContinue

# ── 2. sign our own binaries (third-party/runtime DLLs keep their vendors' signatures) ──
$own = Get-ChildItem $publish -File | Where-Object { $_.Name -like "Neoray*.exe" -or $_.Name -like "Neoray*.dll" } |
    ForEach-Object FullName
Write-Host "==> Signing $($own.Count) binaries" -ForegroundColor Cyan
Invoke-Sign $own

if ($SkipInstaller) { Write-Host "Done (publish only): $publish"; return }

# ── 3. installer ─────────────────────────────────────────────────────
$installer = Join-Path $out "Neoray-Setup-$Version.exe"
$nsis = Find-MakeNsis
$nsisArgs = @("/V2", "/DVERSION=$Version", "/DSOURCE_DIR=$publish", "/DOUT_FILE=$installer")
if ($signArgs) {
    # NSIS runs this on the generated uninstaller before packing it (%1 = file).
    $quoted = ($signArgs | ForEach-Object { if ($_ -match '\s') { "`"$_`"" } else { $_ } }) -join ' '
    $nsisArgs += "/DSIGN_CMD=`"$signtool`" sign /fd sha256 /tr $timestamp /td sha256 /d Neoray $quoted `"%1`""
}
Write-Host "==> Building installer" -ForegroundColor Cyan
Push-Location (Join-Path $PSScriptRoot "installer")
try {
    & $nsis @nsisArgs "neoray.nsi"
    if ($LASTEXITCODE -ne 0) { throw "makensis failed" }
} finally { Pop-Location }

# ── 4. sign installer + checksum ─────────────────────────────────────
Invoke-Sign @($installer)
$hash = (Get-FileHash $installer -Algorithm SHA256).Hash.ToLowerInvariant()
"$hash  $(Split-Path $installer -Leaf)" | Out-File -Encoding ascii "$installer.sha256"

# Same file under a fixed name, so the README's button can always link to
# releases/latest/download/Neoray-Setup.exe. Upload both pairs to each release.
$latest = Join-Path $out "Neoray-Setup.exe"
Copy-Item $installer $latest -Force
"$hash  Neoray-Setup.exe" | Out-File -Encoding ascii "$latest.sha256"

Write-Host ""
Write-Host "Installer : $installer" -ForegroundColor Green
Write-Host "SHA-256   : $hash"
Write-Host "Signed    : $([bool]$signArgs)"
