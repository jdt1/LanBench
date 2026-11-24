# Validation record

## Version 1.1.0 — 2026-11-24

Built on Windows x64 with .NET SDK 10.0.303 and bundled .NET runtime 10.0.15. The publish directory contains only `LanBench.exe`, with no companion runtime, DLL or PDB.

Tested release SHA-256: `803f5171513e80c9c18f1634876af4720b50ade09dada49870028f5235bb887c`.

### Automated evidence

All **16 core tests** passed inside a copied portable EXE with external runtime lookup disabled. They cover bounded handshakes; discovery validation; loss/P95/jitter; paused receiver rejection; multi-stream aggregate caps and delivery feedback; continuous cancellation/restart; echo and diagnostic ICMP; 100 ms scheduling; real multicast discovery; simultaneous sending/receiving; receiver interruption; Pull direction/cap; live Pull cap changes and disconnect cancellation; remote pause; all-peer latency; and independence from unresponsive peers.

The all-peer test creates three echo endpoints and three independent monitoring fleets. All six directed paths collected 16–17 responses in 1.7 seconds. A separate silent-peer test retained the healthy peer's cadence while recording 800 ms probe timeouts. This validates the fixed 100 ms scheduling design, not hard real-time timing under every load.

Independent EXE processes verified Push and Pull over loopback. A four-stream, five-second, 30 Mb/s Push delivered **18,675,000 bytes**, with **18,562,500 bytes** receiver-confirmed. A three-second, 16 Mb/s Pull delivered **5,980,000 bytes** in the reverse direction. Discovery and automatic peer latency also passed; the sender recorded 44 echo replies without selecting a peer in a UI.

The native GUI smoke test exercised automatic availability, incoming Push, locally initiated Push and Pull, Stop / pause, Resume availability, counters, chart sampling and the application icon. Embedded runtime license export and the executable icon were verified. The final rendered interface was visually inspected. The README screenshot uses explicitly labeled simulated data.

Evidence: [packaged summary](evidence/v1.1.0-summary.json), [individual tests](evidence/v1.1.0-self-tests.json), [reproducible verification](../tools/verify-release.ps1) and [Windows CI](https://github.com/jdt1/LanBench/actions/workflows/build.yml). Earlier issued evidence remains under its original version identifier.

### Boundaries

- Physical Ethernet throughput between this PC and jim-laptop has **not** been measured with this release, and no laptop deployment is asserted.
- Actual UAC interaction and remote Windows Firewall policy effectiveness remain unverified.
- Discovery is verified across local instances and independent EXEs, not every VLAN, switch, Wi-Fi isolation policy or firewall profile.
- No ARM64 release, 24-hour soak, high-speed-NIC qualification, or every Windows/DPI configuration is claimed.
- 10 Hz is a fixed 100 ms schedule; Windows timer/scheduler jitter remains possible. UDP RTT includes application scheduling at both ends.
- Bandwidth caps control aggregate payload pacing, not exact per-packet Ethernet wire rate.
