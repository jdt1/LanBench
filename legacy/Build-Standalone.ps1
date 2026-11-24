$ErrorActionPreference = 'Stop'
$scriptText = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'Standalone-Laptop.ps1') -Raw
$archive = Join-Path $PSScriptRoot 'iperf-3.22.1-win64.zip'
if ((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash -ne 'E6E4121D5BFF91D13A07DC84C7CADF222CCA93A5ADCEC3DF21A03CA384604962') { throw 'Unexpected archive checksum' }
$payload = [Convert]::ToBase64String([IO.File]::ReadAllBytes($archive), [Base64FormattingOptions]::InsertLineBreaks)
$header = @'
@echo off
setlocal
title Ethernet throughput server
set "ETHERNET_LAUNCHER=%~f0"
set "ETHERNET_MODE=%~1"
powershell.exe -NoProfile -ExecutionPolicy Bypass -Command "try { $text = [IO.File]::ReadAllText($env:ETHERNET_LAUNCHER); $script = ($text -split '(?m)^# POWERSHELL_PAYLOAD\r?$', 2)[1] -split '(?m)^# ZIP_PAYLOAD\r?$', 2; & ([scriptblock]::Create($script[0])); exit $global:LASTEXITCODE } catch { Write-Host ($_ | Out-String) -ForegroundColor Red; if ($env:ETHERNET_MODE -ne '/check') { Read-Host 'Startup failed. Press ENTER to close' }; exit 1 }"
if /I "%ETHERNET_MODE%"=="/check" exit /b
echo.
echo The server window has closed. Press any key to close this launcher.
pause >nul
exit /b
# POWERSHELL_PAYLOAD
'@
$content = $header.TrimEnd() + "`r`n" + $scriptText.TrimEnd() + "`r`n# ZIP_PAYLOAD`r`n" + $payload + "`r`n"
$content = $content -replace "(?<!`r)`n", "`r`n"
$target = Join-Path $PSScriptRoot 'START-ON-JIM-LAPTOP.cmd'
[IO.File]::WriteAllText($target, $content, [Text.Encoding]::ASCII)
Copy-Item -LiteralPath $target -Destination (Join-Path (Split-Path $PSScriptRoot) 'START-ON-JIM-LAPTOP.cmd') -Force
Get-Item $target | Select-Object FullName,Length
