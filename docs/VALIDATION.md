# Validation record

## Version 1.1.1 — 2026-11-24

Built on Windows x64 with .NET SDK 10.0.303 and bundled runtime 10.0.15. The publish directory contains only `LanBench.exe`.

Tested EXE SHA-256: `8f9c160d085344ca42182778ab9bc1b3df702912f9f3a6b798bdf59084456ea7`.

### Reproduction and correction

The released 1.1.0 EXE reproduced **302.7 Mb/s** socket-sent throughput at a 500 Mb/s cap with eight streams in a five-second loopback test. Its pacing scheduler reset overdue deadlines to the current time, discarding timer-wakeup credit. A deterministic 15.625 ms timer-quantum regression failed on that code (67.11 Mb/s for a simulated single stream).

The corrected scheduler retains at most 50 ms of credit. That same regression now achieves about 499 Mb/s. Additional checks bound catch-up after 100 seconds idle, reset the schedule on a cap change and verify cancellation in uncapped mode. Actual TCP tests cover one stream at 500 Mb/s and eight streams at 100, 500 and 900 Mb/s. These measure a two-second payload interval after one second of warm-up, excluding first-use JIT and connection setup from the steady-state rate. The separate-process checks below still include startup.

### Packaged results

All **19 core tests** passed inside an isolated copy of the portable EXE with external runtime lookup disabled. The suite includes the pacing regressions plus protocol bounds, discovery, statistics, pause/restart, aggregate limits, delivery feedback, continuous cancellation, simultaneous send/receive, Pull cap changes, remote stop and all-peer 10 Hz latency.

Independent EXEs measured receiver payload at a **500 Mb/s** target:

| Direction | Streams | Duration | Received rate | Payload bytes |
|---|---:|---:|---:|---:|
| Push | 8 | 5 s | 498.61 Mb/s | 313,131,008 |
| Pull | 8 | 3 s | 495.46 Mb/s | 188,219,392 |

The verification script enforces 475–525 Mb/s for both directions. Discovery, automatic peer latency, embedded licenses and executable icon checks passed. Native GUI smoke exercised availability, Push, Pull, pause/resume and chart samples using isolated loopback/ephemeral ports alongside an existing app. The README preview uses simulated data; the product layout is unchanged in this patch.

Evidence: [old-build reproduction](evidence/v1.1.1-baseline.json), [packaged summary](evidence/v1.1.1-summary.json), [individual tests](evidence/v1.1.1-self-tests.json), [verification script](../tools/verify-release.ps1) and [Windows CI](https://github.com/jdt1/LanBench/actions/workflows/build.yml). Earlier issued evidence retains its original version identifiers.

### Boundaries

- Updated physical Ethernet throughput to jim-laptop has **not** been measured. No replacement of either running desktop or laptop app is asserted.
- Remote firewall/UAC effectiveness, every Windows/DPI configuration, 24-hour soak and high-speed NIC qualification remain unverified.
- The limiter controls long-term aggregate payload rate. Catch-up may produce short bursts; TCP, CPU, link capacity and OS scheduling can still limit achieved throughput.
- Fixed 10 Hz latency means a 100 ms schedule, with Windows scheduling jitter possible. UDP RTT includes application processing at both ends.
- This patch retains protocol 2. Upgrade both devices so whichever acts as sender uses the corrected limiter.
