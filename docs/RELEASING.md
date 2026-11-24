# Release procedure

1. Update `Directory.Build.props`, `Defaults.Version`, manifest version, `docs/CHANGELOG.md` and release notes together.
2. Run `dotnet run --project tests/LanBench.Tests -c Release`.
3. Run `tools/build.ps1`, then `tools/verify-release.ps1`. Inspect the rendered preview and the verification JSON. Preserve the physical-network validation boundary.
4. Commit the source and documentation, push `main`, and wait for Windows CI to pass.
5. Generate the checksum manifest and publish the single EXE:

```powershell
$exe = 'artifacts\win-x64\LanBench.exe'
'{0}  LanBench.exe' -f (Get-FileHash $exe -Algorithm SHA256).Hash.ToLowerInvariant() | Set-Content artifacts\SHA256SUMS.txt
gh release create v1.1.0 $exe artifacts\SHA256SUMS.txt --repo jdt1/LanBench --target main --title 'LanBench 1.1.0' --notes-file docs\release-v1.1.0.md
```

6. Verify the repository is still private, the release is published, the tag matches the intended commit, and downloaded asset hashes match local artifacts. Never replace an existing version's bytes silently; publish a new version.

The GUI and measurement engine are built from the repository. The archived script prototype and iperf binaries are not dependencies or release assets. Building for `win-arm64` is supported by the build script as a developer option, but no ARM64 artifact is released without native validation.
