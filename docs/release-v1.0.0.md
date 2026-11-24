LanBench is a portable native Windows app for LAN throughput and latency testing. Run the same single EXE on each device; no installer, PowerShell script, iperf download or installed .NET runtime is needed.

- Automatic discovery with receiver readiness and busy state.
- Send/receive controls, aggregate bandwidth targets, uncapped loading and 1–32 TCP streams.
- Continuous or timed runs, automatic reconnect, and simultaneous send/receive.
- Live throughput graphs, receiver-confirmed speed, 10 Hz ICMP or app-echo latency, P95, jitter and ping loss.
- Interface selection, link/CPU counters, recent events and CSV export.
- Explicit LAN firewall setup and removal, with ordinary non-elevated app startup.

Download **LanBench.exe** for Windows x64. Choose Receive → Start receiving on one device, then Send → select the peer → Start sending on the other. Use Enable LAN access on both devices if needed.

Validation includes 11 packaged engine tests, real UDP discovery, data transfer between independent EXE processes, GUI send/receive/start/stop checks, and an isolated single-EXE run with runtime lookup disabled. These are same-host checks; two-device physical Ethernet performance and elevated firewall setup on the laptop are not yet validated. The EXE is unsigned.

See the repository user guide and validation record for details. SHA256SUMS.txt identifies the exact release executable.
