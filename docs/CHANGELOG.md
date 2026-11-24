# Changelog

## 1.1.1 — 2026-11-24

- Fix bandwidth caps undershooting at high rates: 500 Mb/s could deliver roughly 300 Mb/s with eight streams. Preserve up to 50 ms of pacing credit when Windows wakes a delay late, while bounding catch-up bursts.
- Add coarse-timer, idle-credit, live-cap and high-rate TCP regression tests. Check packaged Push and Pull at 500 Mb/s.
- Isolate GUI verification on loopback and ephemeral ports so it can run alongside an open app.

## 1.1.0 — 2026-11-24

- Define and implement Push (this PC to peer) and Pull (peer to this PC), both initiated from one window. Pull carries the stream count, duration and live aggregate cap; disconnect and pause cancel its remote sender.
- Opening the app makes it available. Remove the additional incoming-tests checkbox. Stop / pause blocks new tests; Resume availability restores access. Keep simultaneous Push in both directions possible.
- Measure every discovered peer with fixed 10 Hz UDP echo, including idle and paused peers. Show per-peer RTT/loss and retain history when selection changes. CSV identifies the peer associated with sampled latency.
- Add Copy/Clear and more visible lines to the console. Keep Start/Stop visible while the settings panel scrolls.
- Bump wire/discovery protocol to 2. All peers must update together.
- Extend core and packaged checks for Pull, live remote caps, remote pause, all-peer latency, timeout independence and separate-process Pull. Physical laptop Ethernet and remote firewall behavior remain unverified.

## 1.0.0 — 2026-11-24

- First native Windows single-EXE release: discovery, continuous/timed TCP tests, aggregate caps, throughput graphs, selected-peer latency, CSV, explicit firewall setup and embedded runtime.
- Archive the script prototype. Validate the portable EXE, independent-process discovery/transfer and native GUI controls on one host.
