# NetBridge by imonz

Portable, zero-installation Windows 10/11 desktop utility to share active VPN tunnels or adapter-less local proxies (V2Ray, Xray, sing-box, Nekoray, Clash, Hiddify) over **Mobile Hotspot** (with live Wi-Fi QR Code) or **Ethernet LAN Cable** via **Wintun + tun2socks + WinRT + Windows ICS**.

## Requirements
- Windows 10 (19041+) or Windows 11 (x64)
- Administrator privileges (configured automatically via `Properties/app.manifest`)
- .NET 10 SDK (`net10.0-windows10.0.19041.0`) to build locally

## Build Portable Single-File `.exe`
1. Place `wintun.dll` (amd64) and `tun2socks.exe` (windows-amd64) inside `NetBridge/Assets/Native/`.
2. Run:
   ```powershell
   dotnet publish NetBridge/NetBridge.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true
   ```
3. Or push a git tag (e.g., `git tag v1.0.0 && git push origin v1.0.0`) to let `.github/workflows/release.yml` fetch the native binaries, compile `NetBridge.exe`, and publish a GitHub Release automatically.

Developed by **imonz** — https://imonz.ir
