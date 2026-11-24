PORTABLE ETHERNET THROUGHPUT TEST - Windows x64

On jim-laptop:
1. Copy START-ON-JIM-LAPTOP.cmd to the laptop. It is a single self-contained
   file with iperf embedded; no companion files or internet are required.
2. Connect Ethernet.
3. Double-click START-ON-JIM-LAPTOP.cmd and accept the administrator prompt.
4. Leave the window showing READY open. Note its Ethernet IPv4 address.
   Startup errors remain visible. Logs and the extracted executable are in
   %LOCALAPPDATA%\EthernetThroughput\3.22.1. No software is installed.
   Optional local check without administrator rights:
   START-ON-JIM-LAPTOP.cmd /check

On jim-desktop (this PC):
1. Open C:\Users\jimdt\temp\ethernet-throughput.
2. Double-click RUN-DESKTOP-TEST.cmd if the laptop shows 192.168.2.176.
   For a different address, in PowerShell run:
   .\RUN-DESKTOP-TEST.cmd 192.168.2.176
   Replace that IP with the actual address shown on the laptop.

The default is CONTINUOUS simultaneous traffic in both directions, until
Ctrl+C. Eight parallel streams per direction, uncapped TCP, no test files
or disk I/O apart from result logs. This intentionally saturates the LAN
link. Failed connections retry after 3 seconds; there is no overall time
limit. The 5-second connection timeout only limits each connection attempt.

For the optional finite 60-second upload/download/duplex suite:
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Run-Desktop-Test.ps1 -Mode All -Seconds 60

For ten minutes of maximum simultaneous load, run on the desktop:
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Run-Desktop-Test.ps1 -Mode Duplex -Seconds 600

Other parameters: -Server IP -BindAddress LOCAL_ETHERNET_IP -Streams 16
-Mode Upload|Download|Duplex|All -Seconds 0 -Port 5201
Seconds 0 means continuous (default); Mode All requires a positive duration.

Stop client: Ctrl+C. Stop server: press ENTER in the laptop server window.
Use ENTER rather than closing the server window to ensure cleanup runs.
If forcibly closed, its temporary firewall rule expires on reboot. To remove
leftover rules immediately, run in an administrator PowerShell on the laptop:
Get-NetFirewallRule -PolicyStore ActiveStore -Name 'PortableIperf-*' -ErrorAction SilentlyContinue | Remove-NetFirewallRule

The server only permits TCP from 192.168.2.100, bound to the selected physical
Ethernet adapter. No service, scheduled task, installation or persistent
firewall setting is created. With several active Ethernet adapters, run the
standalone launcher; it selects the route to the desktop or asks for an IP.
The optional Start-Laptop-Server.ps1 also accepts -BindAddress IP. If the
desktop IP changes, pass -AllowedClient NEW_DESKTOP_IP to the server as well.
Wi-Fi and virtual/VPN interfaces are excluded by the address selector.

Results: results\TIMESTAMP\Upload.log, Download.log, Duplex.log and adapter
statistics. Read the live SUM throughput; duplex has separate
TX/RX totals. Negotiated speed is a ceiling, not measured payload throughput.
The desktop currently negotiates 1 Gbps; TCP payload will be below that in
each direction. A lower result can reflect NIC, switch, CPU, cabling, other
traffic, or the Windows build. This does not benchmark storage or internet.

Bundled tool: iperf3 3.22.1, third-party Windows/Cygwin build by ar51an.
For the desktop, keep bin\cygwin1.dll alongside bin\iperf3.exe.
The standalone laptop launcher extracts its own copy automatically.
Release: https://github.com/ar51an/iperf3-win-builds/releases/tag/3.22.1
Original release archive: iperf-3.22.1-win64.zip
SHA256: e6e4121d5bff91d13a07dc84c7cadf222cca93a5adcec3df21a03ca384604962
The downloaded archive was checked against its GitHub release asset digest.
Options reference: https://software.es.net/iperf/invoking.html
Upstream source/license: https://github.com/esnet/iperf
Cygwin source/license: https://cygwin.com/licensing.html

Validation: see VALIDATION.txt for the actual checks performed here.
