# Build status — v0.0.3

- Source package: prepared.
- Project target: `net11.0-windows`, `win-x64`, self-contained WPF.
- Static XML/XAML parsing: passed.
- GitHub Actions YAML parsing: passed.
- C# delimiter scan: passed (this is not a compiler check).
- XAML event-handler name scan: passed.
- PNG/ICO file inspection: passed.
- .NET compilation: not run; .NET SDK is not installed in the current Linux environment.
- Inno Setup compilation: not run; Inno Setup is Windows-only and unavailable here.
- VPN handshake / DNS / routing test: not run; requires Windows, OpenVPN driver, and an available relay.
- GitHub publication: not run; the connected GitHub integration did not expose a writable existing repository or repository-creation action. `Setup-GitHub.cmd` is included for the user to create/push the repository from Windows after browser authentication.

The source bundle is ready for the Windows GitHub Actions pipeline, but the app is not yet a verified production build until those Windows and live-network tests pass.
