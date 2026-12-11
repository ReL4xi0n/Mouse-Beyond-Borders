# Dot-source this to put the Mouse Beyond Borders dev tools on PATH for the current session only:
#   . scripts\env.ps1
# Nothing is written to user or machine settings.

$root = Join-Path $env:LOCALAPPDATA 'mbb-dev'
$env:DOTNET_ROOT = Join-Path $root 'dotnet'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:JAVA_HOME = Join-Path $root 'jdk17'
$env:ANDROID_HOME = Join-Path $root 'android-sdk'
$env:ANDROID_SDK_ROOT = $env:ANDROID_HOME

$gradleBin = Get-ChildItem (Join-Path $root 'gradle') -Filter 'gradle.bat' -Recurse -ErrorAction SilentlyContinue |
    Select-Object -First 1 | ForEach-Object { $_.DirectoryName }

$paths = @(
    $env:DOTNET_ROOT,
    (Join-Path $env:JAVA_HOME 'bin'),
    (Join-Path $env:ANDROID_HOME 'platform-tools'),
    (Join-Path $env:ANDROID_HOME 'cmdline-tools\latest\bin'),
    $gradleBin
) | Where-Object { $_ }

$env:PATH = (($paths + ($env:PATH -split ';')) | Select-Object -Unique) -join ';'
