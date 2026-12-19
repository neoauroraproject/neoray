<#
  Neoray 0.2.3 release, in two phases (each logs to dist\ship-0.2.3-<phase>.log and leaves
  dist\ship-0.2.3-<phase>.ok or .failed):

    build    dotnet build + tests + installer (build\release.ps1)
    publish  commit, tag v0.2.3, push to origin/main, GitHub release with the installer
#>
param([ValidateSet("build", "publish")][string]$Phase = "build")

$ErrorActionPreference = "Stop"
$Version = "0.2.3"
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root
$dist = Join-Path $root "dist"
New-Item -ItemType Directory -Force $dist | Out-Null
$stem = Join-Path $dist "ship-$Version-$Phase"
Remove-Item "$stem.ok", "$stem.failed" -ErrorAction SilentlyContinue
Start-Transcript -Path "$stem.log" -Force | Out-Null

function Run([string]$what, [scriptblock]$cmd) {
    Write-Host "==> $what" -ForegroundColor Cyan
    & $cmd
    if ($LASTEXITCODE -ne 0) { throw "$what failed (exit $LASTEXITCODE)" }
}

try {
    if ($Phase -eq "build") {
        Run "dotnet --info" { dotnet --version }
        Run "build" { dotnet build Neoray.sln -c Release --nologo -v minimal }
        Run "tests" { dotnet test src\Neoray.Engine.Tests\Neoray.Engine.Tests.csproj -c Release --nologo --no-build -v minimal }
        Run "installer" { powershell -NoProfile -ExecutionPolicy Bypass -File build\release.ps1 -Version $Version }
        $installer = Join-Path $dist "release\Neoray-Setup-$Version.exe"
        if (-not (Test-Path $installer)) { throw "installer missing: $installer" }
        Write-Host ("Installer {0:N1} MB" -f ((Get-Item $installer).Length / 1MB))
        Get-Content "$installer.sha256"
    }
    else {
        $installer = Join-Path $dist "release\Neoray-Setup-$Version.exe"
        $latest = Join-Path $dist "release\Neoray-Setup.exe"
        foreach ($f in @($installer, "$installer.sha256", $latest, "$latest.sha256")) {
            if (-not (Test-Path $f)) { throw "missing ${f}: run the build phase first" }
        }
        $hash = (Get-FileHash $installer -Algorithm SHA256).Hash.ToLowerInvariant()
        $notes = Join-Path $dist "notes-$Version.md"
        $utf8 = New-Object System.Text.UTF8Encoding($false)
        $body = [IO.File]::ReadAllText((Join-Path $PSScriptRoot "notes-$Version.md"), $utf8).Replace("__SHA256__", $hash)
        [IO.File]::WriteAllText($notes, $body, $utf8)

        Run "git status" { git status --short }
        Run "checkout main" { git checkout main }
        $paths = @(
            "README.md", "docs/ROADMAP.md", "docs/LOCKED-FILE.md",
            "build/installer/neoray.nsi", "build/notes-$Version.md", "build/ship-$Version.ps1",
            "src/Neoray.Engine/Locking/LockedConfig.cs", "src/Neoray.Engine/Locking/LockedFile.cs",
            "src/Neoray.Engine/AppEngine.cs", "src/Neoray.Engine.Tests/LockedConfigTests.cs",
            "src/Neoray.App/Neoray.App.csproj", "src/Neoray.App/Program.cs", "src/Neoray.App/App.axaml.cs",
            "src/Neoray.App/Services/LaunchInbox.cs",
            "src/Neoray.App/ViewModels/MainViewModel.cs", "src/Neoray.App/ViewModels/MainViewModel.Import.cs",
            "src/Neoray.App/ViewModels/MainViewModel.Services.cs", "src/Neoray.App/ViewModels/MainViewModel.Launch.cs",
            "src/Neoray.App/Views/MainWindow.axaml", "src/Neoray.App/Views/MainWindow.axaml.cs"
        )
        Run "git add" { git add -- $paths }
        $msg = Join-Path $dist "commit-$Version.txt"
        @"
v${Version}: locked configs as .neoray files

- Lock & share saves a .neoray file (the same sealed bytes as a neoray://lock/1/ link):
  V2Ray/Xray, WireGuard, OpenVPN and Windows VPN servers, one server or a whole group,
  optional password and expiry. Addresses, UUIDs, ports and settings stay hidden.
- .neoray files open by double-click, drop, Add > Choose a file or Ctrl+V on a copied file;
  a running Neoray takes over files and links from a second launch (LaunchInbox).
- Installer registers .neoray, neoray:// and hmray://.
- Group locks name each server; names never come from the links' own remarks.
- docs/LOCKED-FILE.md: the byte layout and rules, for the Android app.

Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>
"@ | ForEach-Object { [IO.File]::WriteAllText($msg, $_, $utf8) }
        Run "commit" { git -c user.name="Aurora Net" commit -F $msg }
        Run "tag" { git tag -a "v$Version" -m "Neoray $Version" }
        Run "push main" { git push origin main }
        Run "push tag" { git push origin "v$Version" }
        Run "keep redesign-v2 in step" { git branch -f redesign-v2 main }

        $gh = Get-Command gh -ErrorAction SilentlyContinue
        if (-not $gh) { throw "GitHub CLI (gh) not found: create the release by hand with $notes and the four files in dist\release" }
        Run "github release" {
            gh release create "v$Version" $installer "$installer.sha256" $latest "$latest.sha256" `
                --repo neoauroraproject/neoray --title "Neoray $Version" --notes-file $notes --latest
        }
        Run "release check" { gh release view "v$Version" --repo neoauroraproject/neoray --json url,assets --jq ".url, (.assets[].name)" }
    }
    New-Item -ItemType File -Force "$stem.ok" | Out-Null
    Write-Host "OK: $Phase" -ForegroundColor Green
}
catch {
    Write-Host "FAILED: $_" -ForegroundColor Red
    $_ | Out-String | Set-Content "$stem.failed"
}
finally {
    Stop-Transcript | Out-Null
}
