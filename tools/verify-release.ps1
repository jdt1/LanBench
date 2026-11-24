[CmdletBinding()]
param([string]$Executable = (Join-Path (Split-Path $PSScriptRoot) 'artifacts\win-x64\LanBench.exe'))
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot
$testDir = Join-Path $repo ('artifacts\verify-' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
New-Item -ItemType Directory -Path $testDir -Force | Out-Null
$isolated = Join-Path $testDir 'LanBench.exe'
Copy-Item -LiteralPath $Executable -Destination $isolated
$processes = [Collections.Generic.List[Diagnostics.Process]]::new()
function Run-LanBench([string]$Arguments) {
    $process = Start-Process -FilePath $isolated -ArgumentList $Arguments -WindowStyle Hidden -PassThru
    $null = $process.Handle
    $processes.Add($process)
    return $process
}
function Finish([Diagnostics.Process]$Process, [int]$Timeout = 60000) {
    if (-not $Process.WaitForExit($Timeout)) { throw "Process $($Process.Id) timed out" }
    if ($Process.ExitCode -ne 0) { throw "Process $($Process.Id) exited $($Process.ExitCode)" }
}
$oldRoot = $env:DOTNET_ROOT
$oldLookup = $env:DOTNET_MULTILEVEL_LOOKUP
try {
    $env:DOTNET_ROOT = Join-Path $testDir 'no-installed-runtime'
    $env:DOTNET_MULTILEVEL_LOOKUP = '0'
    $self = Run-LanBench "--self-test `"$testDir\self-test.json`""
    Finish $self
    $tests = Get-Content "$testDir\self-test.json" -Raw | ConvertFrom-Json
    if (@($tests | Where-Object { -not $_.Passed }).Count) { throw ($tests | Where-Object { -not $_.Passed } | ConvertTo-Json -Depth 5) }
    "PASS: $($tests.Count) packaged self-tests with runtime lookup disabled."
    $licenseExport = Run-LanBench "--licenses `"$testDir\licenses`""
    Finish $licenseExport
    if (@(Get-ChildItem "$testDir\licenses" -Filter *.txt).Count -ne 4) { throw 'Embedded third-party notices missing' }

    $receiver = Run-LanBench "--receive --bind 127.0.0.1 --port 45972 --echo-port 45973 --duration 12 --report `"$testDir\receiver.json`""
    Start-Sleep -Seconds 1
    $sender = Run-LanBench "--send 127.0.0.1 --bind 127.0.0.1 --port 45974 --echo-port 45975 --peer-port 45972 --rate 500 --streams 8 --duration 5 --report `"$testDir\sender.json`""
    Finish $sender
    $puller = Run-LanBench "--pull 127.0.0.1 --bind 127.0.0.1 --port 45976 --echo-port 45977 --peer-port 45972 --rate 500 --streams 8 --duration 3 --report `"$testDir\puller.json`""
    Finish $puller
    Finish $receiver
    $rx = Get-Content "$testDir\receiver.json" -Raw | ConvertFrom-Json
    $tx = Get-Content "$testDir\sender.json" -Raw | ConvertFrom-Json
    $pull = Get-Content "$testDir\puller.json" -Raw | ConvertFrom-Json
    if (-not $rx.success -or -not $tx.success -or $rx.snapshot.ReceivedBytes -lt 12000000 -or $tx.snapshot.ConfirmedBytes -lt 10000000) { throw 'Independent-process transfer did not deliver expected payload' }
    if (@($tx.peers | Where-Object Port -eq 45972).Count -eq 0) { throw 'Independent-process discovery failed' }
    if (-not $pull.success -or $pull.snapshot.ReceivedBytes -lt 4000000 -or $pull.snapshot.SentBytes -ne 0 -or $rx.snapshot.ConfirmedBytes -lt 4000000) { throw 'Independent-process pull direction or delivery failed' }
    if (@($tx.peerLatency | Where-Object probes -ge 20).Count -eq 0) { throw 'Independent-process automatic peer latency failed' }
    $pushSeconds = ([datetime]$tx.endedUtc - [datetime]$tx.startedUtc).TotalSeconds
    $pullSeconds = ([datetime]$pull.endedUtc - [datetime]$pull.startedUtc).TotalSeconds
    $pushMbps = $rx.snapshot.ReceivedBytes * 8 / $pushSeconds / 1e6
    $pullMbps = $pull.snapshot.ReceivedBytes * 8 / $pullSeconds / 1e6
    if ($pushMbps -lt 475 -or $pushMbps -gt 525 -or $pullMbps -lt 475 -or $pullMbps -gt 525) { throw "500 Mb/s cap failed: Push=$pushMbps, Pull=$pullMbps" }
    "PASS: 500 Mb/s target: Push=$([math]::Round($pushMbps,2)), Pull=$([math]::Round($pullMbps,2)) Mb/s."
    "PASS: independent EXEs transferred $($rx.snapshot.ReceivedBytes) bytes, confirmed delivery and discovered their peer."

    $ui = Run-LanBench "--ui-smoke `"$testDir\ui-smoke.json`""
    Finish $ui
    $uiResult = Get-Content "$testDir\ui-smoke.json" -Raw | ConvertFrom-Json
    if (-not $uiResult.passed) { throw ($uiResult | ConvertTo-Json -Depth 5) }
    'PASS: native GUI Push/Pull, pause/resume, chart samples and icon.'
    $preview = Run-LanBench "--render-preview `"$testDir\preview.png`""
    Finish $preview
    if (-not (Test-Path "$testDir\preview.png")) { throw 'Missing preview render' }
    Add-Type -AssemblyName System.Drawing
    $icon = [Drawing.Icon]::ExtractAssociatedIcon($isolated)
    if ($null -eq $icon -or $icon.Width -lt 16) { throw 'Executable icon resource missing' }
    $icon.Dispose()
    [pscustomobject]@{ passed = $true; executableSha256 = (Get-FileHash $isolated -Algorithm SHA256).Hash; tests = $tests.Count; targetMbps = 500; pushMbps = $pushMbps; pullMbps = $pullMbps; receiverBytes = $rx.snapshot.ReceivedBytes; confirmedBytes = $tx.snapshot.ConfirmedBytes; pullReceivedBytes = $pull.snapshot.ReceivedBytes; peerLatency = $tx.peerLatency; ui = $uiResult; physicalLan = 'Not tested by this script'; firewallElevation = 'Not tested by this script' } | ConvertTo-Json -Depth 5 | Set-Content "$testDir\summary.json"
    "Verification evidence: $testDir"
} finally {
    $env:DOTNET_ROOT = $oldRoot
    $env:DOTNET_MULTILEVEL_LOOKUP = $oldLookup
    foreach ($process in $processes) { if (-not $process.HasExited) { Stop-Process -Id $process.Id -ErrorAction SilentlyContinue }; $process.Dispose() }
}
