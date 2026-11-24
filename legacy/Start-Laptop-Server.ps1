#Requires -Version 5.1
#Requires -RunAsAdministrator
[CmdletBinding()]
param(
    [string]$BindAddress,
    [ValidatePattern('^\d{1,3}(\.\d{1,3}){3}$')][string]$AllowedClient = '192.168.2.100',
    [ValidateRange(1024,65535)][int]$Port = 5201
)
. (Join-Path $PSScriptRoot 'Common.ps1')
$serverProcess = $null
$ruleName = 'PortableIperf-' + [guid]::NewGuid().ToString('N')
try {
    $exe = Get-IperfPath
    $wired = Get-WiredAddress $BindAddress
    $logDir = Join-Path $PSScriptRoot 'results'
    New-Item -ItemType Directory -Path $logDir -Force | Out-Null
    $stamp = Get-Date -Format 'yyyyMMdd-HHmmss-fff'
    $outLog = Join-Path $logDir "server-$stamp.log"
    $errLog = Join-Path $logDir "server-$stamp-error.log"
    if (Get-NetTCPConnection -State Listen -LocalPort $Port -ErrorAction SilentlyContinue) { throw "TCP port $Port is already in use. Stop the previous server first." }
    New-NetFirewallRule -Name $ruleName -DisplayName 'Portable iperf Ethernet test (temporary)' -Direction Inbound -Action Allow -Protocol TCP -LocalPort $Port -Program $exe -LocalAddress $wired.Address -RemoteAddress $AllowedClient -InterfaceAlias $wired.Adapter -Profile Any -PolicyStore ActiveStore | Out-Null
    $serverProcess = Start-Process -FilePath $exe -ArgumentList @('-s','-4','-B',$wired.Address,'-p',"$Port",'--forceflush') -WindowStyle Hidden -RedirectStandardOutput $outLog -RedirectStandardError $errLog -PassThru
    Start-Sleep -Milliseconds 800
    if ($serverProcess.HasExited) { throw "Server failed to start: $(Get-Content -LiteralPath $errLog -Raw)" }
    Write-Host "`nEthernet server READY on $($wired.Address):$Port" -ForegroundColor Green
    Write-Host "Adapter: $($wired.Adapter) | negotiated link: $($wired.LinkSpeed)"
    Write-Host "Only this desktop is allowed: $AllowedClient"
    Write-Host "On the desktop, run RUN-DESKTOP-TEST.cmd $($wired.Address)"
    Write-Host "Server log: $outLog"
    Write-Host 'Leave this window open during testing.'
    Read-Host 'Press ENTER when finished to stop the server and remove its firewall rule' | Out-Null
}
finally {
    if ($null -ne $serverProcess -and -not $serverProcess.HasExited) { Stop-Process -Id $serverProcess.Id -ErrorAction SilentlyContinue }
    Get-NetFirewallRule -PolicyStore ActiveStore -Name $ruleName -ErrorAction SilentlyContinue | Remove-NetFirewallRule -ErrorAction SilentlyContinue
    Write-Host 'Server stopped; temporary firewall rule removed.'
}
