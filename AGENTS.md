# LanBench development

This is a private JDT Engineering project under `jdt1`, as explicitly requested by Jim. The current product is the native Windows app; `legacy/` contains archived script prototypes only.

- Preserve the single portable EXE distribution. Do not reintroduce external PowerShell, Python, iperf or runtime-install requirements.
- Keep sender rate limits aggregate across all streams. Keep socket-sent and receiver-confirmed counters distinct.
- Require receiver opt-in. Do not add remote execution, file transfer or automatic firewall elevation at ordinary startup.
- Run the core tests and `tools/verify-release.ps1` for network/protocol/release changes. Inspect UI renders after layout changes.
- Distinguish loopback and GUI smoke evidence from physical network and remote firewall validation.
- Use the approved `assets/jdt.ico` in both executable and application window. Keep branding assets unmodified.
- Keep `DEPLOYMENT.md`, the manual and validation record current. Never silently replace published version bytes.
