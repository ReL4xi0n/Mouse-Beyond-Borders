# Mouse Beyond Borders - developer toolchain setup (no admin rights needed).
# Installs into %LOCALAPPDATA%\mbb-dev: .NET 10 SDK, Temurin JDK 17, Android SDK, Gradle.
# Safe to re-run: anything already installed is skipped.
# Usage:  powershell -ExecutionPolicy Bypass -File scripts\setup-dev.ps1

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

$root = Join-Path $env:LOCALAPPDATA 'mbb-dev'
$dl = Join-Path $root '_downloads'
New-Item -ItemType Directory -Force -Path $root, $dl | Out-Null

function Get-File([string]$url, [string]$dest) {
    if (-not (Test-Path $dest)) {
        Write-Host "  downloading $url"
        Invoke-WebRequest -Uri $url -OutFile $dest -UseBasicParsing
    }
}

function Expand-Zip([string]$zip, [string]$dest) {
    New-Item -ItemType Directory -Force -Path $dest | Out-Null
    # tar.exe (bsdtar) ships with Windows 10 1803+ and is much faster than Expand-Archive.
    & tar.exe -xf $zip -C $dest
    if ($LASTEXITCODE -ne 0) { throw "tar failed for $zip" }
}

# --- .NET 10 SDK -------------------------------------------------------------
$dotnetDir = Join-Path $root 'dotnet'
if (-not (Test-Path (Join-Path $dotnetDir 'dotnet.exe'))) {
    Write-Host '[.NET] installing SDK 10.0'
    $installer = Join-Path $dl 'dotnet-install.ps1'
    Get-File 'https://dot.net/v1/dotnet-install.ps1' $installer
    & $installer -Channel 10.0 -InstallDir $dotnetDir -NoPath
} else { Write-Host '[.NET] already installed' }

# --- JDK 17 (Temurin) --------------------------------------------------------
$jdkDir = Join-Path $root 'jdk17'
if (-not (Test-Path (Join-Path $jdkDir 'bin\java.exe'))) {
    Write-Host '[JDK] installing Temurin 17'
    $zip = Join-Path $dl 'jdk17.zip'
    Get-File 'https://api.adoptium.net/v3/binary/latest/17/ga/windows/x64/jdk/hotspot/normal/eclipse' $zip
    $tmp = Join-Path $dl 'jdk17-extract'
    if (Test-Path $tmp) { Remove-Item -Recurse -Force $tmp }
    Expand-Zip $zip $tmp
    $inner = Get-ChildItem $tmp -Directory | Select-Object -First 1
    Move-Item $inner.FullName $jdkDir
    Remove-Item -Recurse -Force $tmp
} else { Write-Host '[JDK] already installed' }
$env:JAVA_HOME = $jdkDir

# --- Android SDK -------------------------------------------------------------
$sdkDir = Join-Path $root 'android-sdk'
$cmdline = Join-Path $sdkDir 'cmdline-tools\latest'
if (-not (Test-Path (Join-Path $cmdline 'bin\sdkmanager.bat'))) {
    Write-Host '[Android] installing command-line tools'
    $zip = Join-Path $dl 'cmdline-tools.zip'
    Get-File 'https://dl.google.com/android/repository/commandlinetools-win-13114758_latest.zip' $zip
    $tmp = Join-Path $dl 'cmdline-extract'
    if (Test-Path $tmp) { Remove-Item -Recurse -Force $tmp }
    Expand-Zip $zip $tmp
    New-Item -ItemType Directory -Force -Path (Split-Path $cmdline) | Out-Null
    Move-Item (Join-Path $tmp 'cmdline-tools') $cmdline
    Remove-Item -Recurse -Force $tmp
} else { Write-Host '[Android] command-line tools already installed' }

$sdkmanager = Join-Path $cmdline 'bin\sdkmanager.bat'
$packages = @('platform-tools', 'platforms;android-36', 'build-tools;36.0.0')
$missing = $packages | Where-Object {
    -not (Test-Path (Join-Path $sdkDir ($_ -replace ';', '\')))
}
if ($missing) {
    Write-Host "[Android] accepting licenses and installing: $($missing -join ', ')"
    # Windows PowerShell does not forward piped input to a .bat file, so answer the
    # license prompts by redirecting a file of "y" lines through cmd.exe instead.
    $yesFile = Join-Path $dl 'yes.txt'
    Set-Content -Path $yesFile -Value (1..40 | ForEach-Object { 'y' }) -Encoding ascii
    cmd /c "`"$sdkmanager`" --sdk_root=`"$sdkDir`" --licenses < `"$yesFile`"" | Out-Null
    $pkgArgs = ($missing | ForEach-Object { "`"$_`"" }) -join ' '
    cmd /c "`"$sdkmanager`" --sdk_root=`"$sdkDir`" $pkgArgs < `"$yesFile`"" | Out-Null
    # sdkmanager exits 0 even when it skips packages, so check the result on disk.
    $stillMissing = $packages | Where-Object {
        -not (Test-Path (Join-Path $sdkDir ($_ -replace ';', '\')))
    }
    if ($stillMissing) { throw "sdkmanager did not install: $($stillMissing -join ', ')" }
} else { Write-Host '[Android] SDK packages already installed' }

# --- Gradle ------------------------------------------------------------------
$gradleDir = Join-Path $root 'gradle'
if (-not (Get-ChildItem $gradleDir -Filter 'gradle.bat' -Recurse -ErrorAction SilentlyContinue)) {
    Write-Host '[Gradle] installing current release'
    $info = Invoke-RestMethod 'https://services.gradle.org/versions/current' -UseBasicParsing
    $zip = Join-Path $dl "gradle-$($info.version).zip"
    Get-File $info.downloadUrl $zip
    Expand-Zip $zip $gradleDir
} else { Write-Host '[Gradle] already installed' }

Write-Host ''
Write-Host "Done. Load the tools into your shell with:  . scripts\env.ps1"
