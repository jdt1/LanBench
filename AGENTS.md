# LanBench development

This is a private JDT Engineering project under `jdt1`, as explicitly requested by Jim. The current product is the native Windows app; `legacy/` contains archived script prototypes only.

- Preserve the single portable EXE distribution. Do not reintroduce external PowerShell, Python, iperf or runtime-install requirements.
- Keep sender rate limits aggregate across all streams. Keep socket-sent and receiver-confirmed counters distinct.
- Opening the GUI explicitly enables visible availability for Push/Pull. Pause must stop traffic and refuse both operations; it does not stop discovery or latency. Pull may only request generated test payload back to its TCP source address. Do not add remote shell execution, file transfer or automatic firewall elevation.
- Measure all discovered peers at a fixed 100 ms cadence, independently of UI selection and throughput state.
- Run the core tests and `tools/verify-release.ps1` for network/protocol/release changes. Inspect UI renders after layout changes.
- Distinguish loopback and GUI smoke evidence from physical network and remote firewall validation.
- Use the approved `assets/jdt.ico` in both executable and application window. Keep branding assets unmodified.
- Keep `DEPLOYMENT.md`, the manual and validation record current. Never silently replace published version bytes.
