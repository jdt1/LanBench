# LanBench user guide

## Portable use

Download `LanBench.exe` from the private GitHub release and copy it to a writable folder on each Windows x64 computer. Double-click it. The .NET runtime is bundled and extracts its native runtime components to the standard temporary .NET bundle cache on first use. No installation is required. The current release is unsigned; Windows may show its normal downloaded-app reputation prompt.

Select the actual Ethernet adapter. VPNs and virtual adapters may also appear: the selected address is displayed so the test path is explicit. Peer discovery, app echo and TCP sockets bind to that selection. If an adapter is connected after startup, reopen the app to refresh the adapter inventory.

## LAN access

Click **Enable LAN access** on each computer when Windows blocks discovery or incoming connections. This starts the same EXE in an elevated helper mode and adds three Windows Firewall rules:

| Rule | Scope |
|---|---|
| TCP 45872 | Current EXE path; remote LocalSubnet; all network profiles |
| UDP 45871 and 45873 | Current EXE path; remote LocalSubnet; all network profiles |
| ICMPv4 echo request | Remote LocalSubnet; all profiles; lets Windows answer pings |

The rules persist so subsequent launches need no administrator prompt. Right-click **Enable LAN access** and select **Remove LanBench firewall rules** to remove them. If the EXE moves to another path, run setup again; the rule is replaced with the current path. Existing unrelated firewall rules are not changed. Corporate policy may prevent local allow rules from taking effect.

A manually entered peer across a router requires the appropriate routing and firewall access. The built-in setup deliberately scopes access to local subnets; it does not open the test service to arbitrary remote networks.

## Send and receive

On the destination, choose **Receive**, then **Start receiving**. It appears as **Ready** on other devices. Idle applications advertise themselves but reject test payloads. A receiving node accepts one sender session at a time, with up to 32 streams. A second sender sees a busy response.

On the source, choose **Send**, select a peer or enter an IPv4 address, choose a bandwidth target and click **Start sending**. A manual IPv4 address overrides the selected discovered peer; clear the field to use discovery again.

**Maximum available bandwidth** removes the application rate cap. Otherwise, the numeric target is in decimal megabits per second: 1000 Mb/s is 1 Gb/s. The target is shared across streams. Changing it during a run updates the pacer. TCP backpressure, link capacity, other traffic, CPU and OS scheduling can keep achieved throughput below the requested target. Short sampling intervals can show bursts above it; the limiter controls the long-term offered payload rate, not an exact per-packet wire rate.

Use 8 streams as a starting point. Try 1 to assess a single TCP flow, or more for a high-speed link. More streams are not always faster. The traffic payload is generated in memory; no user files are sent and no bulk test data is written to disk.

The default is **Continuous**. Finite sender runs are available in the Duration box. Continuous runs retry failed connections every three seconds when automatic reconnect is selected. Stop cancels the sender and retries. A receiver interruption or five seconds without receiver feedback ends a sender attempt. The receiver releases a stream after ten seconds without payload.

For simultaneous load in both directions, choose **Send** and check **Also allow incoming tests** on both devices. Select each other and start both. The first sender may retry while waiting for the second device to start. Each side controls its own outgoing bandwidth. Stop on either side also disables its local receive permission, so the other side will report a disconnect or retry.

## Read the graphs

- **Sent** measures bytes accepted by this application's TCP socket writes.
- **Received** measures payload bytes read on this device.
- **Confirmed at peer** measures bytes reported as received by the destination, on approximately 250 ms feedback intervals. It can lag or appear burstier than Sent, particularly just after start or stop.
- Graphs show the latest 120 seconds. The target line appears when the sending cap is enabled.
- Totals are cumulative for the current network-engine instance. Changing adapters rebuilds that engine. Clear graphs clears charts, ping statistics and export samples; it does not reset byte totals.
- Link utilization is the larger of local TX and RX payload rates divided by negotiated NIC speed. It excludes headers and is not the sum of both full-duplex directions.
- CPU is this process's share of all logical processors. It does not include other applications or kernel network processing charged elsewhere.

The negotiated speed is a ceiling. Application payload throughput is lower than wire speed because of protocol overhead. These are LAN memory-to-memory measurements, not disk, SMB or internet speed results.

## Latency

Selecting a peer starts the latency monitor even when no throughput test is running. Receiving also monitors the active sender. Probes are scheduled every 100 ms, with up to ten outstanding probes and an 800 ms timeout. Windows scheduling and load can reduce the effective rate.

**ICMP ping** uses the Windows ping API and follows the OS route to the destination. Its reported time is measured around the API call, so it includes local scheduling/API overhead. It is independent of the TCP payload stream. A host may block ICMP even while TCP works.

**App echo** sends a 16-byte UDP request to the other running LanBench instance and measures its echoed response. It binds to the selected local interface. This is application round-trip latency, not ICMP; it includes scheduling on both endpoints and may increase under CPU load. It does not require the peer to enable receiving.

Failed probes are gaps in the graph, not zero-latency successes. P95, loss and jitter use the latest 60 seconds of results. Jitter is the mean absolute difference between consecutive successful RTT samples; it is not a clock-synchronized one-way delay or RFC RTP jitter estimate. If every ping fails, try app echo and inspect firewall access.

## CSV and diagnostics

**Export CSV** writes up to the latest 14,400 throughput samples, approximately one hour at the normal 250 ms sampling interval. Fields include UTC time, sent/received/confirmed Mb/s, the latest completed ping in milliseconds, rolling ping loss and CPU percentage. The CSV uses decimal points regardless of Windows locale. It contains sampled ping values, not every individual 10 Hz probe. Save another export periodically for longer unattended tests.

The event list retains recent startup, connection and retry messages. Fatal startup error details are written to `%LOCALAPPDATA%\LanBench\last-error.json`; errors remain visible in a dialog.

## Troubleshooting

| Symptom | Check |
|---|---|
| No nearby peers | Same network segment and correct adapter; LAN access on both; Wi-Fi client isolation or blocked multicast/broadcast |
| Peer shows Idle | Click Start receiving there, or enable incoming tests while it sends |
| Connection refused | Peer is closed, wrong IP/port, or receiver service did not start |
| Connection timeout | Firewall, route, disconnected cable, or wrong interface/IP |
| Address/port in use | Close another LanBench instance bound to the same adapter; default data and echo ports are fixed in the GUI |
| Ping loss with working throughput | Switch from ICMP to App echo; verify ICMP firewall policy |
| Low throughput | Link negotiation, CPU, other traffic, NIC/switch/cable, stream count, and receiver-confirmed rate |

Discovery packets are unauthenticated local advertisements. Names are informational, not verified identities. Run the tool on trusted networks and enable receiving only when intended. It has no remote shell, arbitrary file transfer, automatic update or cloud telemetry.
