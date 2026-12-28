# Builds libbox.aar, the cores for Neoray on Android: sing-box's libbox (the tunnel) with Xray compiled
# in (android\xraycore, for the servers sing-box can't speak to), both from the official sources.
#
#   powershell -ExecutionPolicy Bypass -File build\android\build-libbox.ps1 [-Tag v1.14.10]
#
# Needs: Go (any 1.2x; Go fetches the toolchain sing-box asks for), JDK 17, the Android SDK with an
# NDK. Everything it downloads or builds stays in android\.deps (git-ignored), including its own
# GOPATH, so the gomobile it installs does not replace one you already have.
# Output: android\.deps\libbox\libbox.aar

param(
    [string]$Tag = "v1.14.10",
    # A tagged module version: newer Xray commits need a newer Go and pull sing-box's libraries up with them.
    [string]$Xray = "v1.260327.0",
    # The ABIs Neoray ships (NeorayAbis in Neoray.Android.csproj): 64-bit phones and the emulator.
    [string]$Platform = "android/arm64,android/amd64",
    [string]$Sdk = $(if ($env:ANDROID_HOME) { $env:ANDROID_HOME } else { "D:\Android\Sdk" }),
    [string]$Jdk = ""
)

$ErrorActionPreference = "Stop"
$root = Resolve-Path (Join-Path $PSScriptRoot "..\..")
$deps = Join-Path $root "android\.deps"
$src = Join-Path $deps "sing-box"
$out = Join-Path $deps "libbox"
New-Item -ItemType Directory -Force $deps, $out | Out-Null

if (-not $Jdk) {
    $Jdk = Get-ChildItem "C:\Program Files\Microsoft" -Directory -Filter "jdk-17*" -ErrorAction SilentlyContinue |
        Sort-Object Name -Descending | Select-Object -First 1 -ExpandProperty FullName
}
if (-not $Jdk -or -not (Test-Path (Join-Path $Jdk "bin\java.exe"))) { throw "JDK 17 not found; pass -Jdk <folder>." }
$ndk = Get-ChildItem (Join-Path $Sdk "ndk") -Directory -ErrorAction SilentlyContinue |
    Sort-Object Name -Descending | Select-Object -First 1 -ExpandProperty FullName
if (-not $ndk) { throw "No NDK under $Sdk\ndk. Install one with the SDK manager." }

$env:JAVA_HOME = $Jdk
$env:ANDROID_HOME = $Sdk
$env:ANDROID_NDK_HOME = $ndk
$env:GOPATH = Join-Path $deps "gopath"
$env:GOTOOLCHAIN = "auto"
$env:Path = "$Jdk\bin;$($env:GOPATH)\bin;$($env:Path)"

if (-not (Test-Path (Join-Path $src ".git"))) {
    git clone --depth 1 --branch $Tag https://github.com/SagerNet/sing-box.git $src
    if ($LASTEXITCODE -ne 0) { throw "git clone failed" }
} else {
    # Undo what an earlier run changed below (go.mod, the build command).
    git -C $src checkout --quiet -- .
    $have = (git -C $src describe --tags --exact-match 2>$null)
    if ($have -ne $Tag) {
        git -C $src fetch --depth 1 origin tag $Tag
        git -C $src checkout --quiet $Tag
        if ($LASTEXITCODE -ne 0) { throw "checkout $Tag failed" }
    }
}

Push-Location $src
try {
    # The exact gomobile/gobind sing-box's Makefile pins (lib_install).
    go install -v github.com/sagernet/gomobile/cmd/gomobile@v0.1.13
    go install -v github.com/sagernet/gomobile/cmd/gobind@v0.1.13
    if ($LASTEXITCODE -ne 0) { throw "gomobile install failed" }

    # Xray goes into the same library: an app can hold only one Go runtime.
    $xraycore = Join-Path $src "experimental\xraycore"
    New-Item -ItemType Directory -Force $xraycore | Out-Null
    Copy-Item (Join-Path $root "android\xraycore\*.go") $xraycore -Force
    go get "github.com/xtls/xray-core@$Xray"
    if ($LASTEXITCODE -ne 0) { throw "adding Xray $Xray failed" }
    go mod tidy
    if ($LASTEXITCODE -ne 0) { throw "go mod tidy failed" }
    $builder = Join-Path $src "cmd\internal\build_libbox\main.go"
    $code = [IO.File]::ReadAllText($builder)
    $bind = 'args = append(args, "./experimental/libbox")'
    if (-not $code.Contains($bind)) { throw "sing-box $Tag builds libbox differently; update this script" }
    [IO.File]::WriteAllText($builder, $code.Replace($bind, 'args = append(args, "./experimental/libbox", "./experimental/xraycore")'))

    # gomobile's work folder from an earlier, interrupted run makes it fail with "The file exists".
    Remove-Item (Join-Path $src "build") -Recurse -Force -ErrorAction SilentlyContinue

    # Started through .NET's Process, not directly: a PowerShell child inherits Windows' hidden
    # per-drive variables ("=D:=D:\..."), which make gomobile panic ("malformed env var"). .NET builds
    # the child's environment itself and leaves those out.
    $psi = [Diagnostics.ProcessStartInfo]::new((Get-Command go).Source, "run ./cmd/internal/build_libbox -target android -platform $Platform")
    $psi.UseShellExecute = $false
    $psi.WorkingDirectory = $src
    foreach ($k in @($psi.Environment.Keys)) { if ($k.StartsWith("=")) { $psi.Environment.Remove($k) | Out-Null } }
    $p = [Diagnostics.Process]::Start($psi)
    $p.WaitForExit()
    if ($p.ExitCode -ne 0) { throw "libbox build failed (exit $($p.ExitCode))" }

    Copy-Item libbox.aar (Join-Path $out "libbox.aar") -Force
    if (Test-Path libbox-legacy.aar) { Copy-Item libbox-legacy.aar (Join-Path $out "libbox-legacy.aar") -Force }
    Set-Content (Join-Path $out "VERSION") "$Tag, Xray $Xray" -Encoding ascii
    Get-ChildItem $out | Format-Table Name, Length
} finally {
    Pop-Location
}
