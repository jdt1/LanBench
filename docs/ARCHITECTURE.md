# Architecture and protocol

Native Windows Forms references a platform-neutral .NET core library. There are no third-party NuGet dependencies. Charts use native text rendering and double-buffered GDI+ lines; network operations are asynchronous. Throughput counters are sampled by the UI every 250 ms.

## Discovery and availability

Selected IPv4 interfaces announce JSON every 1.5 seconds to `239.255.77.71:45871` (TTL 1) and directed subnet broadcast. `Kind=lanbench.hello`, protocol **2**, instance ID, name, TCP/echo ports, availability, activity and link speed are included. The source IP comes from the datagram, not JSON. Self, malformed, incompatible and over-2048-byte packets are ignored. At most 256 peers are retained; visible peers expire after eight seconds.

The core receiver defaults to disabled. The GUI explicitly enables availability when opened; the window displays this state. Pause cancels incoming streams, remote-requested senders and the UI's own outgoing test/retries. Discovery and echo remain active. One outgoing and one incoming session can coexist. The GUI permits a local Push while receiving for two-way load.

## Push protocol

Each stream uses a bound TCP socket with Nagle disabled on port 45872. A 4-byte little-endian JSON length (1–2048) precedes `TransferHello`: magic `LanBench`, version 2, operation `push`, session GUID, name, stream index and count. A framed `TransferReply` accepts/rejects it. Handshakes have a four-second deadline; at most 64 pending/active inbound clients and 32 streams per session are admitted. Session identity includes source IP, GUID, expected stream count and unique stream index.

Accepted streams carry generated random payload. A shared rate scheduler reserves transmission time across all streams. It preserves up to 50 ms of elapsed-time credit when a delay wakes late, then catches up within that bounded allowance. Discarding this credit caused severe high-rate undershoot on Windows. The bound prevents long idle periods from becoming unlimited bursts; cap changes reset the schedule. No busy-spin or system timer-resolution changes are used. [Task.Delay depends on the system clock](https://learn.microsoft.com/dotnet/api/system.threading.tasks.task.delay), so short sleeps cannot be assumed precise. Zero Mbps is uncapped. Buffers are pooled; counters are atomic. Every 250 ms the receiver returns an 8-byte little-endian cumulative byte counter over the reverse half of that TCP stream. Sender feedback readers sum deltas. Five seconds without feedback or ten seconds without incoming payload ends a stream.

TCP provides reliable delivery, but this is not a per-block integrity test. Socket-written and receiver-confirmed bytes are separate; the final feedback tail may be omitted on stop. There are no file paths, shell commands, disk payloads or compression.

## Pull protocol

A Pull initiator first enables its receiver, then opens a control connection to the peer's same TCP port. Its `TransferHello` uses operation `pull`, the local receiving port, desired streams, aggregate Mbps and duration (0 = continuous). The peer validates bounds, availability and outgoing-sender state before replying.

The peer starts its normal Push sender back to the control connection's **source IP** and requested receiving port. There is no request field for a third-party destination IP. The return listener must speak LanBench to accept payload. The initiator receives and plots bytes; the remote sender owns socket-sent and receiver-confirmed counters.

The control connection remains open. The initiator sends framed `PullHeartbeat` messages every 500 ms, carrying the current cap. The peer applies changed caps without resetting an unchanged scheduler. EOF, invalid control data, a three-second heartbeat timeout, pause or node shutdown cancels the remote sender. Completion or failure returns a final framed `TransferReply`. Timed tests stop without reconnect; continuous retry policy belongs to the initiating UI.

Version 1.0.0 is intentionally incompatible. Use matching versions on all devices.

## Continuous peer latency

`PeerLatency` owns one `LatencyMonitor` per distinct discovered address/echo-port pair, including manual targets. UI selection only chooses a view; it does not control scheduling. Each entry keeps statistics and a bounded 1250-sample history. Updates add new peers, retain unchanged monitors and dispose departed ones. Headless mode runs the same fleet monitor.

Each monitor uses an immutable 100 ms periodic timer and an 800 ms probe deadline. A stalled peer does not delay probes to another. Pending work is bounded at 16 per peer; overload counts as a failed probe instead of silently skipping it. Windows scheduling is not hard real time. Histories are sorted by probe start time for graphing even if completions arrive out of order.

UDP echo port 45873 accepts only 16-byte packets prefixed `LBNPING1`, with a random nonce checked by the requester. Replies have equal length. A 4096-reply/s ceiling accommodates the 256-peer discovery limit at 10 Hz. RTT includes application and OS scheduling on both ends. An ICMP probe helper remains only for core diagnostics; the GUI always uses UDP echo.

## Packaging and firewall

The EXE is self-contained with `PublishSingleFile` and `IncludeNativeLibrariesForSelfExtract`. Native runtime components unpack into .NET's bundle cache; one EXE is distributed. No PowerShell or iperf subprocess participates in tests. Explicit firewall setup invokes this same EXE with `runas` and uses Windows Firewall COM APIs. Rules are LocalSubnet scoped, with program paths on TCP/UDP.

See [deployment](../DEPLOYMENT.md), [validation](VALIDATION.md) and [manual](USER-GUIDE.md).
