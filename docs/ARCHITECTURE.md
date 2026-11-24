# Architecture and protocol

The native Windows Forms app references a platform-neutral .NET core library. There are no third-party NuGet dependencies. Charts use GDI+ drawing in a double-buffered native control. Network operations run asynchronously; the UI samples transfer counters every 250 ms and receives latency updates independently.

```mermaid
flowchart LR
  A[Windows UI] --> B[TransferNode]
  A --> C[DiscoveryService]
  A --> D[LatencyMonitor]
  B <-->|TCP 45872: payload and byte feedback| E[Peer TransferNode]
  C <-->|UDP 45871: multicast and broadcast| F[Peer discovery]
  D <-->|ICMP or UDP 45873| G[Windows ping or peer echo]
```

## Discovery

Each selected IPv4 interface emits a JSON announcement every 1.5 seconds to `239.255.77.71:45871` with multicast TTL 1 and its directed subnet broadcast. Announcements include `Kind=lanbench.hello`, protocol version 1, an instance GUID, machine name, TCP/echo ports, receiver state and negotiated link speed. The peer address is taken from the datagram source, not a claimed JSON address. Self, malformed, incompatible and over-2048-byte packets are ignored. The cache is limited to 256 peers and displayed peers expire after eight seconds.

## TCP transfer

Each parallel stream uses a separate bound TCP socket with Nagle disabled. It begins with a 4-byte little-endian JSON length (1–2048), then a `TransferHello` containing `Magic=LanBench`, version 1, session GUID, sender name, stream index and stream count. A length-prefixed JSON reply accepts or rejects the stream. Handshakes have a four-second deadline. A receiver caps pending/active clients at 64 and valid streams per sender at 32; session identity includes source address, session GUID, expected stream count and unique stream index.

After acceptance, the sender writes generated random payload bytes. A shared scheduler reserves byte transmission time across every sending stream. Zero Mbps disables the limiter; a positive target controls aggregate payload bytes per second. Buffers are pooled. The receiver reads into pooled buffers and increments atomic counters. Every 250 ms it returns an 8-byte little-endian cumulative received-byte counter on the reverse half of the stream. Sender feedback readers aggregate deltas. There is no disk payload, remote command execution, file-path protocol or compression.

TCP provides reliable delivery, but the payload is not an integrity test with per-block checksums. Bytes accepted by the sender socket and bytes received by the peer are deliberately distinct counters. Feedback is sampled and may omit the final sub-250 ms tail when stopped.

Receive permission is explicit. Disabling it cancels active receive streams. One incoming sender session is admitted at a time, while an outgoing session may run concurrently. Cancellation closes sockets and releases session bookkeeping. Five seconds without sender-side feedback or ten seconds without incoming payload ends that stream. The UI handles continuous-run reconnects; finite runs do not retry indefinitely.

## Latency

The UDP echo service accepts only 16-byte packets prefixed with `LBNPING1` and echoes them without amplification. A global 1000-reply/s ceiling bounds responses. Probes include an unpredictable nonce and validate the returned bytes. A dedicated monitor schedules probes at 100 ms intervals, limits concurrency to ten and applies an 800 ms deadline. The alternative ICMP implementation uses `System.Net.NetworkInformation.Ping`.

## Portability and firewall

The app publishes self-contained with `PublishSingleFile` and `IncludeNativeLibrariesForSelfExtract`. Core runtime native components are extracted by .NET at runtime; the distributed artifact is one EXE. No PowerShell, shell command or iperf subprocess participates in measurements. The only elevation path is an explicit firewall setup action invoking the same EXE with `runas`, then Windows Firewall COM APIs. Rules are scoped to LocalSubnet, with program paths for TCP/UDP.

See [deployment](../DEPLOYMENT.md), [validation](VALIDATION.md) and [user guide](USER-GUIDE.md).
