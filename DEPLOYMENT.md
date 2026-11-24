# Deployment record

| Field | Record |
|---|---|
| Ownership | JDT Engineering; Jim |
| Status | Local Windows application; no hosted backend |
| Source | Private `https://github.com/jdt1/LanBench`, branch `main` |
| Local checkout | `C:\Users\jimdt\code\LanBench` |
| Distribution | Private GitHub Releases; portable `LanBench.exe` plus SHA-256 manifest |
| Runtime | Self-contained .NET 10 Windows x64; no external runtime installation |
| Network | IPv4 TCP 45872, discovery UDP 45871, fixed peer echo UDP 45873; optional ICMP for external diagnostics |
| Management | Run the EXE locally; administrator permission only for the explicit firewall helper |
| Persistent state | Optional Windows Firewall rules; runtime bundle cache; fatal error report under `%LOCALAPPDATA%\LanBench`; user-selected CSV exports |
| Hosted URLs/servers/secrets | Not applicable; no hosting, credentials or telemetry service |
| Update | Stop tests and close the app, replace the EXE on every peer with the same release asset, then reopen; reapply LAN access if its path changes |
| Rollback | Close the app and run the previous release EXE on all peers; use matching protocol versions; no database migration |
| Build | `tools/build.ps1`; output `artifacts/win-x64/LanBench.exe` |
| Verification | `tools/verify-release.ps1`; read [validation](docs/VALIDATION.md) for evidence and limits |
| Release | [Release procedure](docs/RELEASING.md); version shown in title and file metadata |
| Verification date | 2026-11-24: 1.1.1 packaged EXE, 500 Mb/s Push/Pull checks, discovery/latency and isolated GUI smoke checks |

No installation on jim-laptop is asserted. A source push, release upload and local loopback validation do not establish two-device Ethernet performance or successful firewall elevation on another host.
