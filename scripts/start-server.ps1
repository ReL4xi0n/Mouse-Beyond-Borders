# Installs the companion APK on the phone, (re)starts the input server as the shell user,
# and forwards PC port 27184 to the server's abstract socket @mbb.
# Usage:  . scripts\env.ps1; scripts\start-server.ps1 [-Device <host:port>] [-SkipBuild]

param(
    [string]$Device = '',
    [switch]$SkipBuild
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$package = 'io.github.rel4xi0n.mbb'
$serverClass = "$package.server.Server"
$localPort = 27184

$adbArgs = @()
if ($Device) { $adbArgs = @('-s', $Device) }
function Invoke-Adb { & adb @adbArgs @args; if ($LASTEXITCODE -ne 0) { throw "adb $args failed" } }

if (-not $SkipBuild) {
    Push-Location (Join-Path $repo 'android')
    try { & .\gradlew.bat :app:assembleDebug -q; if ($LASTEXITCODE -ne 0) { throw 'gradle build failed' } }
    finally { Pop-Location }
}
$apk = Join-Path $repo 'android\app\build\outputs\apk\debug\app-debug.apk'

Write-Host "Installing $apk"
Invoke-Adb install -r $apk | Out-Null

$apkPath = ((Invoke-Adb shell pm path $package) -replace '^package:', '').Trim()
Write-Host "APK on phone: $apkPath"

# Stop a server left over from an earlier run (it holds the @mbb socket).
& adb @adbArgs shell "pkill -f $serverClass" 2>$null | Out-Null

$log = Join-Path $env:TEMP 'mbb-server.log'
Write-Host "Starting input server (log: $log)"
Start-Process -FilePath (Get-Command adb).Source -WindowStyle Hidden `
    -ArgumentList ($adbArgs + @('shell', "CLASSPATH=$apkPath app_process / $serverClass")) `
    -RedirectStandardOutput $log -RedirectStandardError "$log.err"

Start-Sleep -Seconds 2
Invoke-Adb forward "tcp:$localPort" 'localabstract:mbb' | Out-Null
Write-Host "Forwarded tcp:$localPort -> localabstract:mbb"
Get-Content $log -ErrorAction SilentlyContinue
