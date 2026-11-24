# Validation record

## Version 1.0.0 — 2026-11-24

Built on Windows x64 with .NET SDK 10.0.303. The portable executable includes the .NET 10.0.15 runtime. The distributed artifact is a single `LanBench.exe`; the publish directory contains no companion DLL, PDB or runtime folder.

Local final executable SHA-256: `9df0f9982bc2068e7a2da060871d53c5a7eeda7080964562651245a49b3d8e29`.

### Automated evidence

All **11** core tests passed when run inside a copied portable EXE with `DOTNET_ROOT` pointing to a nonexistent directory and multilevel runtime lookup disabled:

1. Reject oversized handshakes before payload allocation.
2. Validate discovery packets and derive peer IP from their datagram source.
3. Count failed pings and compute P95/jitter/loss correctly.
4. Reject traffic when the receiver has not opted in.
5. Share a 20 Mb/s target across four streams and receive delivery feedback.
6. Cancel a continuous sender and successfully restart receiving.
7. Exchange app-echo and ICMP latency probes on loopback.
8. Schedule latency probes near 10 Hz (15 responses in 1.6 seconds).
9. Discover two live instances through real UDP multicast sockets.
10. Send and receive simultaneously with independent rate limits.
11. Fault the sender promptly and release its session when the receiver stops.

The packaged verification also launched **two independent EXE processes**. A four-stream, five-second, 30 Mb/s test delivered 18,712,500 payload bytes to the receiver. Receiver-confirmed counters and discovery both passed. This was a same-host loopback test.

The native GUI smoke check initialized real services, used its receive and send controls, transferred payload in both roles, stopped both, accumulated chart samples and verified a nonempty application icon. The released EXE's icon resource was extracted successfully. Embedded runtime license notices were exported from the standalone EXE. The rendered interface was visually inspected; the README screenshot is explicitly labeled as simulated layout data.

Evidence: [packaged summary](evidence/v1.0.0-summary.json), [individual tests](evidence/v1.0.0-self-tests.json), and the reproducible [verification script](../tools/verify-release.ps1). Windows CI runs the same build and verification procedure on repository pushes.

### Boundaries

- Physical Ethernet throughput between this PC and jim-laptop has **not** been measured with this release.
- Actual UAC interaction and Windows Firewall rule effectiveness on the laptop remain unverified. Local source/COM wiring is not proof of a remote policy change.
- Automatic discovery was verified across local instances and separate EXE processes, not across every switch, VLAN, VPN, Wi-Fi isolation policy or firewall profile.
- No ARM64 release, unsigned-app reputation acceptance, 24-hour soak, 10/25/100 Gb/s qualification or every Windows version is claimed.
- The UI's bandwidth cap is an aggregate application-payload target, not an exact per-packet or Ethernet-wire rate guarantee.
- Native GUI controls and engine behavior passed programmatic same-host checks. No remote laptop installation is asserted.
