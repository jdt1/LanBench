LanBench 1.1.0 adds real Push and Pull controls, fixed 10 Hz monitoring of all peers, and revised JDT styling.

- **Push:** this PC sends to the peer. **Pull:** the peer sends here with the cap, streams and duration set in this window; live cap changes are forwarded.
- Opening the app makes it available. No incoming-tests checkbox. **Stop / pause** ends local traffic and refuses new tests; **Wait for peer → Resume availability** restores it.
- Every discovered peer is continuously monitored with 10 Hz UDP app echo, including while paused. Selection only changes the chart/cards. Windows scheduling can add jitter.
- JDT logo, Ink buttons, Panton font roles with Segoe UI fallback, spectrum divider, and a larger dark monospace console with Copy/Clear.

**Update all devices to 1.1.0.** Protocol 2 does not interoperate with 1.0.0. A closed, paused or firewall-blocked peer cannot be forced to participate.

Download `LanBench.exe` and copy it to each Windows x64 device. It is one portable, self-contained EXE. No PowerShell, installer or separately installed runtime. Private release; GitHub access is required. SHA-256 is in `SHA256SUMS.txt`.

All 16 packaged core tests passed. Validation also covers independent EXE Push/Pull/discovery/latency, and native GUI smoke checks. Same-host evidence does not establish physical Ethernet performance or firewall elevation on jim-laptop. See the repository's validation record and manual.
