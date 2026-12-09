1. Application Icon (Included):
   NetBridge/Assets/NetBridge.ico
   - Multi-resolution Windows icon (16x16, 32x32, 48x48, 256x256).
   - Wired into NetBridge.csproj (<ApplicationIcon>) and MainWindow.xaml.
   - Replace this file with your own .ico anytime without changing code.

2. Free Dastkhat Persian/Latin Font (Optional Local Embedding):
   - Download from https://github.com/dastyar-io/dastkhat-font
   - Place Dastkhat-Regular.ttf / Dastkhat-Bold.ttf inside NetBridge/Assets/Fonts/
   - NetBridge.csproj automatically embeds any *.ttf in Assets/Fonts/, and MainWindow.xaml
     falls back cleanly to system Dastkhat, Vazirmatn, Segoe UI, or Tahoma if omitted.
   - GitHub Actions (.github/workflows/release.yml) downloads Dastkhat automatically.

3. Native Tunnel Binaries (Place in NetBridge/Assets/Native/ before local publish):
   - wintun.dll     -> https://www.wintun.net/ (bin/amd64/wintun.dll)
   - tun2socks.exe  -> https://github.com/xjasonlyu/tun2socks/releases/latest (windows-amd64)

   When both files exist in NetBridge/Assets/Native/, NetBridge.csproj automatically embeds
   them inside the portable single-file NetBridge.exe and extracts them to %TEMP%\NetBridge_imonz at runtime.

4. Optional Windows Defender Exclusion (if Defender flags extracted tun2socks.exe):
   Run in elevated PowerShell:
   Add-MpPreference -ExclusionPath "$env:TEMP\NetBridge_imonz"
