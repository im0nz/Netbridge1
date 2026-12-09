# NetBridge by imonz

Portable, zero-installation Windows 10/11 desktop utility to share active VPN tunnels or adapter-less local proxies (V2Ray, Xray, sing-box, Nekoray, Clash, Hiddify) over **Mobile Hotspot** (with live Wi-Fi QR Code) or **Ethernet LAN Cable** via **Wintun + tun2socks + WinRT + Windows ICS**.

## Requirements
- Windows 10 (19041+) or Windows 11 (x64)
- Administrator privileges (configured automatically via `NetBridge/Properties/app.manifest`)
- .NET 10 SDK (`net10.0-windows10.0.19041.0`) if building locally

## Get `NetBridge.exe` via GitHub Actions (Recommended — Zero Setup)
1. Upload all extracted root files (`.github/`, `NetBridge.sln`, `NetBridge/`, `README.md`) to your GitHub repository.
2. Open the **Actions** tab → **Build and Release NetBridge** (or push to `main` / `master` or click **Run workflow**).
3. Download the compiled portable **`NetBridge-win-x64`** artifact containing `NetBridge.exe` (with Wintun, tun2socks, and Dastkhat font embedded).
4. Optional public release: push a version tag (`git tag v1.0.0 && git push origin v1.0.0`) to create a GitHub Release with `NetBridge.exe` attached for in-app auto-updates.

## Build Locally on Windows 10/11
1. Place `wintun.dll` (amd64) and `tun2socks.exe` (windows-amd64) inside `NetBridge/Assets/Native/`.
2. Run:
   ```powershell
   dotnet publish NetBridge/NetBridge.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true
   ```

Developed by **imonz** — https://imonz.ir
