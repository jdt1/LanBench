# Embedded in START-ON-JIM-LAPTOP.cmd by Build-Standalone.ps1.
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2
$serverProcess = $null
$ruleName = $null
$transcribing = $false
$logPath = $null
$exitCode = 0
$global:LASTEXITCODE = 0
try {
    $launcher = $env:ETHERNET_LAUNCHER
    if (-not $launcher -or -not (Test-Path -LiteralPath $launcher)) {
        throw 'The standalone launcher file cannot be found. Save it to the Desktop, then run it again.'
    }
    $checkOnly = $env:ETHERNET_MODE -eq '/check'
    $principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
    $admin = $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
    if (-not $admin -and -not $checkOnly) {
        Write-Host 'Opening the Ethernet server as administrator...'
        $literalPath = $launcher.Replace("'", "''")
        # EncodedCommand removes nested CMD/PowerShell quoting from elevation.
        $bootstrap = "`$env:ETHERNET_LAUNCHER = '$literalPath'; `$env:ETHERNET_MODE = ''; try { `$text = [IO.File]::ReadAllText(`$env:ETHERNET_LAUNCHER); `$script = (`$text -split '(?m)^# POWERSHELL_PAYLOAD\r?$', 2)[1] -split '(?m)^# ZIP_PAYLOAD\r?$', 2; & ([scriptblock]::Create(`$script[0])) } catch { Write-Host (`$_ | Out-String) -ForegroundColor Red; Read-Host 'Startup failed. Press ENTER to continue' }"
        $encoded = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($bootstrap))
        $powerShell = Join-Path $PSHOME 'powershell.exe'
        $child = Start-Process -FilePath $powerShell -Verb RunAs -Wait -PassThru -ArgumentList @('-NoProfile','-NoExit','-ExecutionPolicy','Bypass','-EncodedCommand',$encoded)
        return
    }

    $workDir = Join-Path $env:LOCALAPPDATA 'EthernetThroughput\3.22.1'
    New-Item -ItemType Directory -Path $workDir -Force | Out-Null
    $logPath = Join-Path $workDir ('startup-' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + $PID + '.log')
    Start-Transcript -Path $logPath -Force | Out-Null
    $transcribing = $true
    Write-Host "Startup log: $logPath"
    if (-not [Environment]::Is64BitOperatingSystem) { throw 'This portable iperf build requires 64-bit Windows.' }
    $payload = ([IO.File]::ReadAllText($launcher) -split '(?m)^# ZIP_PAYLOAD\r?$', 2)[1]
    $bytes = [Convert]::FromBase64String($payload.Trim())
    $sha = [Security.Cryptography.SHA256]::Create()
    try { $digest = ([BitConverter]::ToString($sha.ComputeHash($bytes))).Replace('-', '').ToLowerInvariant() } finally { $sha.Dispose() }
    if ($digest -ne 'e6e4121d5bff91d13a07dc84c7cadf222cca93a5adcec3df21a03ca384604962') { throw 'Embedded iperf checksum mismatch. Copy the standalone launcher again.' }
    $exe = Join-Path $workDir 'iperf3.exe'
    $dll = Join-Path $workDir 'cygwin1.dll'
    if (-not (Test-Path -LiteralPath $exe) -or -not (Test-Path -LiteralPath $dll)) {
        $archive = Join-Path $workDir 'iperf-3.22.1-win64.zip'
        [IO.File]::WriteAllBytes($archive, $bytes)
        # Use .NET streams directly to avoid an Expand-Archive overload
        # incompatibility reproduced here under Windows PowerShell 5.1.
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        $zip = [IO.Compression.ZipFile]::OpenRead($archive)
        try {
            foreach ($name in @('iperf3.exe', 'cygwin1.dll')) {
                $entry = $zip.GetEntry($name)
                if ($null -eq $entry) { throw "Embedded archive is missing $name" }
                $source = $entry.Open()
                try {
                    $destination = [IO.File]::Open((Join-Path $workDir $name), [IO.FileMode]::Create)
                    try { $source.CopyTo($destination) } finally { $destination.Dispose() }
                } finally { $source.Dispose() }
            }
        } finally { $zip.Dispose() }
    }
    Write-Host 'Checking the included iperf executable...'
    & $exe --version
    if ($LASTEXITCODE -ne 0) { throw "iperf cannot run on this Windows installation (exit $LASTEXITCODE)." }

    $wired = @(foreach ($nic in @(Get-NetAdapter -Physical | Where-Object { $_.Status -eq 'Up' -and ($_.MediaType -eq '802.3' -or $_.NdisPhysicalMedium -eq 14) })) {
        foreach ($ip in @(Get-NetIPAddress -InterfaceIndex $nic.ifIndex -AddressFamily IPv4 -ErrorAction SilentlyContinue | Where-Object { $_.AddressState -eq 'Preferred' -and $_.IPAddress -notlike '169.254.*' })) {
            [pscustomobject]@{ Address = $ip.IPAddress; Adapter = $nic.Name; Index = $nic.ifIndex; LinkSpeed = $nic.LinkSpeed }
        }
    })
    if ($wired.Count -eq 0) { throw 'No connected Ethernet adapter with an IPv4 address. Plug in the Ethernet cable and run this file again.' }
    $wired | Format-Table | Out-Host
    $selected = $null
    if ($wired.Count -eq 1) { $selected = $wired[0] } else {
        $route = @(Find-NetRoute -RemoteIPAddress '192.168.2.100')
        $candidates = @($wired | Where-Object { $_.Index -in $route.InterfaceIndex })
        if ($candidates.Count -eq 1) { $selected = $candidates[0] } else {
            $answer = Read-Host 'Enter the Ethernet IPv4 address to use from the list above'
            $candidates = @($wired | Where-Object Address -eq $answer)
            if ($candidates.Count -ne 1) { throw 'That address is not in the connected Ethernet list.' }
            $selected = $candidates[0]
        }
    }
    if ($checkOnly) {
        Write-Host 'CHECK PASSED: embedded archive, executable and Ethernet detection work. No firewall rule or server was started.' -ForegroundColor Green
        return
    }
    if (Get-NetTCPConnection -State Listen -LocalPort 5201 -ErrorAction SilentlyContinue) { throw 'Port 5201 is already in use. Close the previous iperf server window, then retry.' }
    $ruleName = 'PortableIperf-' + [guid]::NewGuid().ToString('N')
    New-NetFirewallRule -Name $ruleName -DisplayName 'Portable iperf Ethernet test (temporary)' -Direction Inbound -Action Allow -Protocol TCP -LocalPort 5201 -Program $exe -LocalAddress $selected.Address -RemoteAddress '192.168.2.100' -InterfaceAlias $selected.Adapter -Profile Any -PolicyStore ActiveStore | Out-Null
    $serverLog = Join-Path $workDir ('server-' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '.log')
    $errorLog = $serverLog + '.error.txt'
    $serverProcess = Start-Process -FilePath $exe -ArgumentList @('-s','-4','-B',$selected.Address,'-p','5201','--forceflush') -WindowStyle Hidden -RedirectStandardOutput $serverLog -RedirectStandardError $errorLog -PassThru
    Start-Sleep -Seconds 1
    if ($serverProcess.HasExited) { throw "iperf server exited: $(Get-Content -LiteralPath $errorLog -Raw)" }
    $listening = @(Get-NetTCPConnection -State Listen -LocalPort 5201 -ErrorAction SilentlyContinue | Where-Object { $_.OwningProcess -eq $serverProcess.Id })
    if ($listening.Count -eq 0) { throw 'iperf did not open TCP port 5201. See the server error log.' }
    Write-Host "`nREADY: $($selected.Address):5201 | $($selected.Adapter) | $($selected.LinkSpeed)" -ForegroundColor Green
    Write-Host 'The desktop can now run continuous traffic in both directions.'
    Write-Host "Desktop command: RUN-DESKTOP-TEST.cmd $($selected.Address)"
    Write-Host "Server log: $serverLog"
    Read-Host 'Leave this window open. Press ENTER when finished to stop the server' | Out-Null
} catch {
    $exitCode = 1
    Write-Host "`nSTARTUP FAILED" -ForegroundColor Red
    Write-Host ($_ | Out-String) -ForegroundColor Red
    if ($logPath) { Write-Host "Error details saved to: $logPath" }
    if ($env:ETHERNET_MODE -ne '/check') { Read-Host 'Press ENTER after reading the error' | Out-Null }
} finally {
    if ($null -ne $serverProcess -and -not $serverProcess.HasExited) { Stop-Process -Id $serverProcess.Id -ErrorAction SilentlyContinue }
    if ($ruleName) {
        try {
            Get-NetFirewallRule -PolicyStore ActiveStore -Name $ruleName -ErrorAction SilentlyContinue | Remove-NetFirewallRule -ErrorAction Stop
            Write-Host 'Temporary firewall rule removed.'
        } catch { Write-Warning "Firewall cleanup failed: $_. The temporary rule expires on reboot." }
    }
    if ($transcribing) { Stop-Transcript | Out-Null }
}
if ($exitCode -ne 0) { $global:LASTEXITCODE = $exitCode }
