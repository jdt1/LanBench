# LanBench user guide

## Portable use

Copy the same `LanBench.exe` release to each Windows x64 computer and double-click it. No installation or external .NET runtime is required. Native runtime components unpack into the standard temporary .NET bundle cache. The release is unsigned. Version 1.1.1 retains protocol 2. Update both devices so the actual sender uses the fixed limiter in either Push or Pull.

Select the physical Ethernet interface. The displayed IPv4 address is the one used for discovery, UDP echo and TCP. Virtual/VPN adapters may also appear. Reopen the app to refresh the adapter inventory after connecting an adapter.

## Push, pull and availability

| Action on this PC | Payload direction | What happens on the peer |
|---|---|---|
| **Start push** | This PC → selected peer | The available peer receives automatically |
| **Start pull** | Selected peer → this PC | The available peer starts a sender with the cap, streams and duration chosen here |
| **Wait for peer** | No locally initiated traffic | Peers can start either test while this PC is available |
| **Stop / pause** | Ends local sending and receiving | This PC refuses new pushes and pull requests until resumed |

Opening LanBench makes that device **Available** (shown as **Ready** in the peer list). No extra incoming-tests checkbox or second click is required. The console records TX/RX and the remote address, including when another device requested a sender here. The selected direction controls the next locally initiated test; counters always describe this PC.

You can initiate both Push and Pull from one PC. You cannot force a device whose app is closed, paused, busy in the required direction, or blocked by its firewall. Choose **Wait for peer → Resume availability** on a paused device, or start a local test to resume it. Pausing does not disable discovery or latency.

Select a peer or enter a manual IPv4 address. The manual field overrides the selected row; clear it to use discovery. One incoming sender session and one outgoing sender session can run at once. For full-duplex load, select **Push** on both devices, select each other, and start both. Each side sets its own outgoing cap.

**Maximum available bandwidth** removes the application rate cap. Otherwise the target is decimal megabits per second: 1000 Mb/s is 1 Gb/s. It is shared across all streams. Changing the cap during Push changes the local pacer; during Pull the new cap is sent to the remote pacer within about 500 ms. TCP backpressure, overhead, CPU and OS scheduling can keep throughput below the target. Short samples can burst above it; it is a long-term payload-rate target, not an exact wire-rate guarantee. Up to 50 ms of timing credit compensates for late Windows timer wakeups without accumulating unlimited idle credit.

Eight streams is the default; use one to assess a single flow or up to 32 to exercise a fast link. Payload is generated in memory. No user files are transmitted or written as test data.

**Continuous** runs until stopped. Timed runs are also available. Continuous tests retry failed connections every three seconds when **Reconnect automatically** is checked. Stop on the initiating PC cancels its retries. Stop on a remote peer ends the transfer and pauses that peer; the initiator may keep retrying and resume when the peer becomes available. A Pull control-channel disconnect or missing heartbeat stops the remote sender, with a three-second heartbeat deadline.

## Latency on every peer

Every discovered peer is probed independently at a **fixed 100 ms interval (10 Hz per peer)**, regardless of which row is selected, whether a throughput test is running, or whether the device is paused. Every app runs the same monitoring, so each pair is measured from both ends. Manual targets are monitored too.

There is no rate or ICMP/echo selector. The measurement is **UDP application round-trip latency**, using the other LanBench instance's echo service on the selected interface. It includes application and OS scheduling at both endpoints; it is not ICMP ping or one-way latency. Windows is not a real-time scheduler, so individual intervals can have timing jitter.

The peer table shows each device's latest RTT and loss. Selecting a row changes only the latency chart and cards; its existing history is retained. The connection text identifies the chart's peer and total monitored peers. Graphs retain about two minutes per peer. Peers that disappear from discovery are removed after approximately eight seconds.

Probes have an 800 ms deadline and overlap so a timeout does not slow the next probe. Failed probes are gaps, not zero-latency values. Loss, P95 RTT and jitter cover 60 seconds. Jitter is the mean absolute difference between successive successful RTTs. Under severe scheduling stalls, bounded work prevents unlimited pending requests; skipped work is counted as loss. A firewall-blocked echo service can show loss even while TCP works.

## Throughput charts and counters

- **Sent**: payload accepted by this PC's TCP socket writes.
- **Received**: payload read by this PC. This is the primary result during Pull.
- **Confirmed at peer**: this PC's sent payload reported as received by its peer, at roughly 250 ms intervals. It can lag or look burstier. It is zero on a receive-only Pull initiator.
- The target line reflects the initiating UI's cap. Graphs show 120 seconds.
- Byte totals are cumulative until the network engine is rebuilt by changing adapters. **Clear graphs** clears histories, statistics and export samples, not totals or active tests.
- Link utilization is the larger of TX and RX payload rate divided by negotiated link speed, not the sum of both directions. CPU is this process's share of all logical processors.

These are LAN memory-to-memory measurements. They do not measure disk, SMB or internet speed, and exclude Ethernet/IP/TCP overhead.

## LAN access

Use **Enable LAN access** when Windows blocks discovery or incoming tests. It explicitly launches the same EXE with administrator permission to add these Windows Firewall rules:

| Rule | Scope |
|---|---|
| TCP 45872 | Current EXE path, LocalSubnet, all network profiles |
| UDP 45871 and 45873 | Current EXE path, LocalSubnet, all profiles |
| ICMPv4 echo request | LocalSubnet, all profiles; optional support for external Windows ping diagnostics |

No administrator prompt is needed for ordinary startup. Rules persist. Right-click the button to remove the three rules. After moving the EXE, rerun setup so its program path is updated. Corporate policy may override local rules. Pull uses the same TCP port; no extra port is required.

Discovery uses multicast and directed broadcast on the local segment. Routed peers require a manual address and appropriate routing/firewall access; the built-in firewall setup is scoped to local subnets.

## Export and console

**Export CSV** writes up to 14,400 throughput samples (about an hour at 250 ms). It includes UTC, local TX/RX/confirmed rates, latest selected-peer RTT/loss, CPU and `ping_peer_endpoint`. That endpoint identifies the latency result if selection changes during the session. Numbers use decimal points. This export contains sampled RTTs, not every 10 Hz probe from every peer.

The dark **Console log** uses monospace text, timestamps and roughly nine visible lines at the default size. Scroll to inspect recent events; **Copy** copies the retained log and **Clear** empties it. Around 800–1000 lines are retained. Fatal startup details also go to `%LOCALAPPDATA%\LanBench\last-error.json`.

## Troubleshooting

| Symptom | Check |
|---|---|
| No peers | Same app version, network segment, correct adapter and LAN access; Wi-Fi client isolation may block discovery |
| Peer is Paused | Resume availability there; requests cannot override pause |
| Peer is Active | One sender per direction is allowed; inspect its console or stop its current test |
| Connection refused/timed out | Open app, correct address, firewall, route and cable |
| Address/port in use | Another instance is already using the selected interface's fixed GUI ports |
| Echo loss while TCP works | UDP 45873 access, CPU load, network loss and remote app responsiveness |
| Low throughput | NIC negotiation, stream count, CPU, background traffic, switch/cable and receiver-confirmed rate |

Use trusted networks. Discovery and test requests are unauthenticated; an available app permits LAN peers to generate test traffic. Names are informational. There is no remote shell, arbitrary file transfer, auto-update or cloud telemetry.
