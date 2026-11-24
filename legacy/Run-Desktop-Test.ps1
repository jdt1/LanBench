#Requires -Version 5.1
[CmdletBinding()]
param(
    [ValidatePattern('^\d{1,3}(\.\d{1,3}){3}$')][string]$Server = '192.168.2.176',
    [string]$BindAddress = '192.168.2.100',
    [ValidateSet('All','Upload','Download','Duplex')][string]$Mode = 'Duplex',
    [ValidateRange(0,86400)][int]$Seconds = 0,
    [ValidateRange(1,128)][int]$Streams = 8,
    [ValidateRange(1024,65535)][int]$Port = 5201
)
. (Join-Path $PSScriptRoot 'Common.ps1')
if ($Seconds -eq 0 -and $Mode -eq 'All') { throw 'Continuous mode needs one direction mode. Use -Mode Duplex, or add -Seconds 60 for a finite three-phase suite.' }
$exe = Get-IperfPath
$wired = Get-WiredAddress $BindAddress
$route = @(Find-NetRoute -RemoteIPAddress $Server -LocalIPAddress $wired.Address)
if (-not ($route | Where-Object { $_.InterfaceIndex -eq $wired.Index })) { throw 'The destination does not have a route using the selected Ethernet address.' }
$logDir = Join-Path $PSScriptRoot ('results\' + (Get-Date -Format 'yyyyMMdd-HHmmss-fff'))
New-Item -ItemType Directory -Path $logDir -Force | Out-Null
$wired | ConvertTo-Json | Set-Content (Join-Path $logDir 'adapter.json')
Get-NetAdapterStatistics -Name $wired.Adapter | ConvertTo-Json -Depth 4 | Set-Content (Join-Path $logDir 'adapter-before.json')
Write-Host "Ethernet $($wired.Address) -> $Server | link $($wired.LinkSpeed)"
if ($Seconds -eq 0) {
    Write-Host "CONTINUOUS uncapped TCP; $Streams streams per direction; runs until Ctrl+C."
    Write-Host 'If the server is unavailable or the connection drops, retry every 3 seconds.'
} else {
    Write-Host "Uncapped TCP; $Streams streams; $Seconds measured seconds per phase, plus 3 seconds warm-up."
}
Write-Host 'This deliberately saturates the Ethernet link. Ctrl+C stops the test.'
$phases = if ($Mode -eq 'All') { @('Upload','Download','Duplex') } else { @($Mode) }
try {
    foreach ($phase in $phases) {
        $iperfArgs = @('-4','-c',$Server,'-B',$wired.Address,'-p',"$Port",'-P',"$Streams",'-t',"$Seconds",'-O','3','-b','0','-i','1','--forceflush','--connect-timeout','5000','--get-server-output')
        if ($phase -eq 'Download') { $iperfArgs += '-R' }
        if ($phase -eq 'Duplex') { $iperfArgs += '--bidir' }
        Write-Host "`n=== $phase ===" -ForegroundColor Cyan
        $log = Join-Path $logDir "$phase.log"
        ('iperf3 ' + ($iperfArgs -join ' ')) | Set-Content -LiteralPath $log
        do {
            ('Connection attempt: ' + (Get-Date -Format o)) | Tee-Object -FilePath $log -Append
            # Windows PowerShell wraps native stderr in ErrorRecords. Capture it
            # without aborting so failed connections can be retried and logged.
            $savedErrorPreference = $ErrorActionPreference
            $PSNativeCommandUseErrorActionPreference = $false
            try {
                $ErrorActionPreference = 'Continue'
                & $exe @iperfArgs 2>&1 | ForEach-Object { $_.ToString() } | Tee-Object -FilePath $log -Append
                $iperfExitCode = $LASTEXITCODE
            } finally {
                $ErrorActionPreference = $savedErrorPreference
            }
            if ($Seconds -gt 0) {
                if ($iperfExitCode -ne 0) { throw "iperf3 failed ($iperfExitCode). Start the laptop server and use its displayed Ethernet IPv4 address. See $log" }
                break
            }
            Write-Host "Connection ended (exit $iperfExitCode). Retrying $Server`:$Port in 3 seconds; Ctrl+C stops." -ForegroundColor Yellow
            Start-Sleep -Seconds 3
        } while ($true)
    }
}
finally {
    Get-NetAdapterStatistics -Name $wired.Adapter | ConvertTo-Json -Depth 4 | Set-Content (Join-Path $logDir 'adapter-after.json')
    Write-Host "`nResults: $logDir"
}
