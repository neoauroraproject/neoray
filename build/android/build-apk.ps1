# Builds the Neoray Android APK.
#
#   powershell -ExecutionPolicy Bypass -File build\android\build-apk.ps1 [-Configuration Release] [-Install]
#
# Needs: the .NET "android" workload, JDK 17, the Android SDK, and libbox.aar from build-libbox.ps1.
# Output: src\Neoray.Android\bin\<Configuration>\net9.0-android\dev.neoproject.neoray-Signed.apk
# -Install puts it on the one connected phone or emulator with adb.

param(
    [ValidateSet("Debug", "Release")] [string]$Configuration = "Debug",
    [string]$Sdk = $(if ($env:ANDROID_HOME) { $env:ANDROID_HOME } else { "D:\Android\Sdk" }),
    [string]$Jdk = "",
    [switch]$Install
)

$ErrorActionPreference = "Stop"
$root = Resolve-Path (Join-Path $PSScriptRoot "..\..")
$project = Join-Path $root "src\Neoray.Android\Neoray.Android.csproj"

if (-not $Jdk) {
    $Jdk = Get-ChildItem "C:\Program Files\Microsoft" -Directory -Filter "jdk-17*" -ErrorAction SilentlyContinue |
        Sort-Object Name -Descending | Select-Object -First 1 -ExpandProperty FullName
}
if (-not $Jdk) { throw "JDK 17 not found; pass -Jdk <folder>." }
if (-not (Test-Path (Join-Path $root "android\.deps\libbox\libbox.aar"))) {
    throw "libbox.aar is missing: run build\android\build-libbox.ps1 first."
}

# EmbedAssembliesIntoApk: a Debug build otherwise uses "fast deployment" and leaves the .NET assemblies
# out of the APK, so it only runs when deployed by the Install target, not when installed with adb.
dotnet build $project -c $Configuration -p:AndroidSdkDirectory="$Sdk" -p:JavaSdkDirectory="$Jdk" -p:EmbedAssembliesIntoApk=true
if ($LASTEXITCODE -ne 0) { throw "build failed" }

$apk = Get-ChildItem (Join-Path $root "src\Neoray.Android\bin\$Configuration") -Recurse -Filter "*-Signed.apk" |
    Sort-Object LastWriteTime -Descending | Select-Object -First 1
"APK: $($apk.FullName) ($([math]::Round($apk.Length / 1MB, 1)) MB)"

if ($Install) {
    & (Join-Path $Sdk "platform-tools\adb.exe") install -r $apk.FullName
    if ($LASTEXITCODE -ne 0) { throw "adb install failed" }
}
