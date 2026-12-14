# Runs every unit test: the PC (xUnit) and the phone server (JUnit). Exits non-zero if any fails.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
. (Join-Path $PSScriptRoot 'env.ps1')

& dotnet test (Join-Path $root 'pc\tests\Mbb.Core.Tests') --nologo -v q
$pc = $LASTEXITCODE

Push-Location (Join-Path $root 'android')
try { & .\gradlew.bat :app:testDebugUnitTest -q; $phone = $LASTEXITCODE } finally { Pop-Location }

$results = Get-ChildItem (Join-Path $root 'android\app\build\test-results\testDebugUnitTest\*.xml') |
    ForEach-Object { [xml]$x = Get-Content $_; $x.testsuite }
$tests = ($results | Measure-Object -Property tests -Sum).Sum
$failed = ($results | Measure-Object -Property failures -Sum).Sum + ($results | Measure-Object -Property errors -Sum).Sum
Write-Output "phone: $tests tests, $failed failed"

if ($pc -ne 0 -or $phone -ne 0 -or $failed -ne 0) { exit 1 }
Write-Output 'ALL GREEN'
