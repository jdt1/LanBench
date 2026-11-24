<p align="center"><picture><source media="(prefers-color-scheme: dark)" srcset="assets/jdt-logo-horizontaal-tagline-kleur-op-donker.svg"><img src="assets/jdt-logo-horizontaal-tagline-kleur.svg" alt="JDT Engineering" width="460"></picture></p>

<h1 align="center">LanBench</h1>

<p align="center">Portable Windows LAN throughput and latency testing.</p>

<p align="center"><img src="assets/spectrumlijn.svg" alt="" width="100%"></p>

Run the same **single EXE** on each Windows device. LanBench discovers peers on the selected local network, generates continuous or timed TCP traffic at an aggregate bandwidth target, and charts throughput alongside 10 Hz latency probes. It uses a native Windows Forms interface and an in-process C# network engine: no PowerShell launcher, Python, browser, iperf download, installer or separately installed .NET runtime.

**[Download the portable EXE](https://github.com/jdt1/LanBench/releases/latest/download/LanBench.exe)** · [Releases](https://github.com/jdt1/LanBench/releases) · [User manual](docs/USER-GUIDE.md) · [Validation](docs/VALIDATION.md) · [Deployment](DEPLOYMENT.md)

The repository and releases are private; sign in with an account that has access.

![LanBench interface preview with simulated data](docs/interface-preview.png)

*Interface preview; displayed measurements are simulated for layout verification.*

## Start a test

1. Copy `LanBench.exe` to both devices and open it. Select the physical Ethernet interface on each.
2. If needed, click **Enable LAN access** on each device and accept the Windows administrator prompt. The app itself runs without elevation.
3. Both apps start **Available**. Select the peer on the PC where you want to control the test.
4. Choose **Push · this PC → peer** to send, or **Pull · peer → this PC** to make that peer send here. Set the sender's target in Mb/s, or leave **Maximum available bandwidth** checked.
5. Click **Start push** or **Start pull**. Continuous is the default. **Stop / pause** ends local traffic and refuses new tests; **Wait for peer → Resume availability** makes the PC available again.

No click on the other PC is needed once its app is open and available. A paused, closed or firewall-blocked peer cannot be forced to participate. Update every device to **1.1.1** for accurate high-rate caps in either direction. It retains protocol 2; it does not mix with 1.0.0.

Peer discovery is local to a network segment. For a routed peer or a network that blocks discovery, use its IPv4 address. Ordinary LAN operation needs no internet connection.

## Features

| Feature | Behavior |
|---|---|
| Automatic discovery | UDP multicast plus directed broadcast; devices advertise Ready, Active or Paused |
| Sending and receiving | Push and Pull initiated from either available device; one incoming and one outgoing sender session, each up to 32 streams |
| Bandwidth control | Aggregate TCP payload target across all streams, adjustable while sending; uncapped mode for saturation |
| Bidirectional loading | Start a Push on each device; each direction has its own target |
| Live charts | Sent, received and receiver-confirmed throughput; 120-second rolling graphs |
| Latency | Fixed 10 Hz UDP app echo for every discovered peer, continuously, including while paused; per-peer RTT and loss |
| Quality metrics | Ping loss, P95 RTT and mean successive RTT difference over the last 60 seconds |
| Session controls | Continuous, 30-second, 60-second, 5-minute and 10-minute sender runs; auto-reconnect for continuous runs |
| Diagnostics | NIC link speed, transferred GB, link utilization, process CPU and a scrollable dark monospace console with Copy/Clear |
| Export | CSV of the latest hour of 250 ms throughput samples, with selected-peer endpoint, latest ping/loss and CPU |
| Portable startup | Runtime included in the EXE; clear error reporting; no mandatory administrator startup |

Windows x64 is the release target. This version uses IPv4 and its own versioned protocol; it is not wire-compatible with iperf. See the manual for measurement semantics, firewall behavior and limits.

## Build and verify

Requires Windows and the .NET 10 SDK for development only.

```powershell
dotnet run --project tests/LanBench.Tests -c Release
.\tools\build.ps1
.\tools\verify-release.ps1
```

The portable output is `artifacts\win-x64\LanBench.exe`. The build rejects companion files. `verify-release.ps1` copies only the EXE to a separate directory, disables external .NET runtime lookup, runs the packaged tests, transfers data between independent EXE processes, verifies discovery, exercises native GUI controls, checks the icon and renders the interface.

[Windows CI](.github/workflows/build.yml) repeats this build and verification on pushes and pull requests. [Architecture and protocol](docs/ARCHITECTURE.md) explains the engine; [release instructions](docs/RELEASING.md) describe publication.

## Project records

- [Deployment and rollback](DEPLOYMENT.md): local application, no hosted backend.
- [Validation](docs/VALIDATION.md): exact evidence and untested boundaries.
- [Changelog](docs/CHANGELOG.md): changes by release.
- [Legacy scripts](legacy/README.md): the original Ethernet script prototype, archived rather than used by the app.
- [Third-party notices](THIRD-PARTY-NOTICES.md): bundled .NET runtime and branding sources.

The project lives under `jdt1` as explicitly requested by Jim, overriding the draft SOP-001 organization default. Source and releases remain private. The approved JDT icon and unmodified logo/spectrum SVGs come from `jdt-knowledge/assets`, originating in `jdtengineering/jdt-branding`. The icon SHA-256 is `5fc5eb7debfbb30f5e2cfc012bcd841dba0dd5e3b91402485d6144140e42cd90`. The in-app horizontal PNG logo comes directly from `jdt-branding`. Headings use installed Panton Narrow ExtraBold, body Panton Light and labels/buttons Panton SemiBold, with Segoe UI fallback. The console uses Consolas.

<p align="center"><img src="assets/spectrumlijn.svg" alt="" width="100%"></p>
<p align="center"><sub>JDT Engineering · Contactweg 47 · 1014 AN Amsterdam · <a href="https://jdtengineering.nl">jdtengineering.nl</a></sub></p>
