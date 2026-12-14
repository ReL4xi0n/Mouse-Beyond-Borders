# Logs, every 10 s, whether the phone is still reachable over adb and which Wi-Fi access point (BSSID) it uses.
# Used to find out why wireless debugging drops on the office Wi-Fi (suspected: roaming between access points).
# Usage:  . scripts\env.ps1; scripts\watch-wifi.ps1 -Device <ip:port> [-Log <file>]

param(
    [Parameter(Mandatory)] [string]$Device,
    [string]$Log = (Join-Path $env:TEMP 'mbb-wifi-watch.log')
)

$host_ = $Device.Split(':')[0]
"time`tadb`tbssid`trssi`tfreq`tadb_wifi_enabled`tping_ms" | Set-Content $Log
while ($true) {
    $state = (cmd /c "adb -s $Device get-state 2>&1") -join ' '
    $bssid = $rssi = $freq = $enabled = '-'
    if ($state -eq 'device') {
        $line = (cmd /c "adb -s $Device shell cmd wifi status 2>&1" | Select-String 'BSSID' | Select-Object -First 1)
        if ($line -match 'BSSID: ([0-9a-f:]+)') { $bssid = $Matches[1] }
        if ($line -match 'RSSI: (-?\d+)') { $rssi = $Matches[1] }
        if ($line -match 'Frequency: (\d+)') { $freq = $Matches[1] }
        $enabled = (cmd /c "adb -s $Device shell settings get global adb_wifi_enabled 2>&1") -join ''
    }
    $ping = Test-Connection $host_ -Count 1 -ErrorAction SilentlyContinue
    $ms = if ($ping) { $ping.ResponseTime } else { 'lost' }
    "$(Get-Date -Format HH:mm:ss)`t$state`t$bssid`t$rssi`t$freq`t$enabled`t$ms" | Add-Content $Log
    Start-Sleep -Seconds 10
}
