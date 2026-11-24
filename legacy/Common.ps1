Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Get-IperfPath {
    $exe = Join-Path $PSScriptRoot 'bin\iperf3.exe'
    if (-not (Test-Path -LiteralPath $exe)) { throw 'Extract the entire ZIP first, including the bin folder.' }
    return $exe
}

function Get-WiredAddress {
    param([string]$RequestedAddress)
    $choices = @(foreach ($nic in @(Get-NetAdapter -Physical | Where-Object { $_.Status -eq 'Up' -and $_.MediaType -eq '802.3' })) {
        foreach ($ip in @(Get-NetIPAddress -InterfaceIndex $nic.ifIndex -AddressFamily IPv4 -ErrorAction SilentlyContinue | Where-Object { $_.AddressState -eq 'Preferred' -and $_.IPAddress -notlike '169.254.*' })) {
            [pscustomobject]@{ Address = $ip.IPAddress; Adapter = $nic.Name; Index = $nic.ifIndex; LinkSpeed = $nic.LinkSpeed }
        }
    })
    if ($RequestedAddress) { $choices = @($choices | Where-Object { $_.Address -eq $RequestedAddress }) }
    if ($choices.Count -eq 0) { throw "No connected physical Ethernet adapter with a usable IPv4 address ($RequestedAddress). Connect Ethernet and retry." }
    if ($choices.Count -gt 1) {
        $choices | Format-Table | Out-Host
        throw 'Multiple Ethernet addresses found. Rerun with -BindAddress followed by the Ethernet IPv4 address to use.'
    }
    return $choices[0]
}
