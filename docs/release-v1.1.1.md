LanBench 1.1.1 fixes bandwidth caps undershooting at high rates. The previous release reproduced about 303 Mb/s with a 500 Mb/s setting and eight streams.

The limiter now preserves bounded pacing credit when Windows wakes a delay late, rather than discarding that time. Catch-up is limited to 50 ms; long idle periods cannot accumulate an unlimited burst. The cap remains shared across all streams, with no busy-spin or system timer changes.

Regression tests cover coarse timer wakeups, bounded idle credit, live cap changes, and actual TCP at 100, 500 and 900 Mb/s. Packaged verification checks both Push and Pull at 500 Mb/s. GUI checks now use isolated loopback ports so they can run alongside an open app.

**Update both devices** so the actual sender has the fix in either direction. Wire protocol remains 2. Download `LanBench.exe`, close the old app, replace it and reopen. The Windows x64 release remains one portable EXE with no runtime installation. SHA-256 is in `SHA256SUMS.txt`.

Measurements are local loopback checks; the updated build has not yet been measured across the physical laptop Ethernet link. See the repository validation record for exact results.
