import csprojRaw from '../../NetBridge/NetBridge.csproj?raw';
import manifestRaw from '../../NetBridge/Properties/app.manifest?raw';
import modelsRaw from '../../NetBridge/Models/NetworkModels.cs?raw';
import vpnDetectorRaw from '../../NetBridge/Services/VpnDetectorService.cs?raw';
import tunBridgeRaw from '../../NetBridge/Services/TunBridgeService.cs?raw';
import hotspotIcsRaw from '../../NetBridge/Services/HotspotAndIcsService.cs?raw';
import updaterRaw from '../../NetBridge/Services/GitHubUpdaterService.cs?raw';
import profileTrayRaw from '../../NetBridge/Services/ProfileAndTrayService.cs?raw';
import localizationRaw from '../../NetBridge/Services/LocalizationService.cs?raw';
import convertersRaw from '../../NetBridge/Converters/ValueConverters.cs?raw';
import viewModelRaw from '../../NetBridge/ViewModels/MainViewModel.cs?raw';
import appXamlRaw from '../../NetBridge/App.xaml?raw';
import appXamlCsRaw from '../../NetBridge/App.xaml.cs?raw';
import mainWindowXamlRaw from '../../NetBridge/Views/MainWindow.xaml?raw';
import mainWindowXamlCsRaw from '../../NetBridge/Views/MainWindow.xaml.cs?raw';
import workflowRaw from '../../NetBridge/.github/workflows/release.yml?raw';
import assetsReadmeRaw from '../../NetBridge/Assets/README-ASSETS.txt?raw';
import readmeRaw from '../../NetBridge/README.md?raw';

export interface ProjectFileEntry {
  path: string;
  category: 'Project' | 'Services' | 'UI & ViewModel' | 'CI/CD & Docs';
  language: 'xml' | 'csharp' | 'yaml' | 'markdown' | 'text';
  summary: string;
  content: string;
}

export const NETBRIDGE_FILES: ProjectFileEntry[] = [
  {
    path: 'NetBridge/NetBridge.csproj',
    category: 'Project',
    language: 'xml',
    summary: '.NET 10 Windows 10/11 single-file configuration, NuGet dependencies, and embedded native Wintun/tun2socks resources.',
    content: csprojRaw,
  },
  {
    path: 'NetBridge/Properties/app.manifest',
    category: 'Project',
    language: 'xml',
    summary: 'UAC requireAdministrator elevation manifest and PerMonitorV2 DPI awareness.',
    content: manifestRaw,
  },
  {
    path: 'NetBridge/Models/NetworkModels.cs',
    category: 'Project',
    language: 'csharp',
    summary: 'Domain models for VPN/Proxy sources, Ethernet NICs, Smart DNS presets, Connected Clients, Quick Presets, and Cleanup State.',
    content: modelsRaw,
  },
  {
    path: 'NetBridge/Services/VpnDetectorService.cs',
    category: 'Services',
    language: 'csharp',
    summary: 'Process & adapter scanner, Win32 PID-to-TCP listener port lookup, icon extraction, and real SOCKS5/HTTP connectivity verification.',
    content: vpnDetectorRaw,
  },
  {
    path: 'NetBridge/Services/TunBridgeService.cs',
    category: 'Services',
    language: 'csharp',
    summary: 'Extracts embedded wintun.dll + tun2socks.exe to %TEMP%\\NetBridge_imonz and configures the NetBridge-TUN adapter without routing loops.',
    content: tunBridgeRaw,
  },
  {
    path: 'NetBridge/Services/HotspotAndIcsService.cs',
    category: 'Services',
    language: 'csharp',
    summary: 'WinRT NetworkOperatorTetheringManager, COM HNetCfg.HNetShare ICS, Smart DNS, Console Mode UPnP/MTU, Kill-Switch, and Crash-Proof Cleanup.',
    content: hotspotIcsRaw,
  },
  {
    path: 'NetBridge/Services/GitHubUpdaterService.cs',
    category: 'Services',
    language: 'csharp',
    summary: 'Checks imonz/NetBridge GitHub Releases, downloads the new portable .exe with progress, and performs self-replacing restart.',
    content: updaterRaw,
  },
  {
    path: 'NetBridge/Services/ProfileAndTrayService.cs',
    category: 'Services',
    language: 'csharp',
    summary: 'Dynamic green/red System Tray icon, Quick Preset JSON persistence, and Start with Windows registry integration.',
    content: profileTrayRaw,
  },
  {
    path: 'NetBridge/Services/LocalizationService.cs',
    category: 'Services',
    language: 'csharp',
    summary: 'Live English / Persian (RTL/LTR) localization service with persistent language preference.',
    content: localizationRaw,
  },
  {
    path: 'NetBridge/ViewModels/MainViewModel.cs',
    category: 'UI & ViewModel',
    language: 'csharp',
    summary: 'CommunityToolkit.Mvvm orchestration, QRCoder Wi-Fi payload generation, 1.5s Kill-Switch watchdog, and connected client telemetry.',
    content: viewModelRaw,
  },
  {
    path: 'NetBridge/Views/MainWindow.xaml',
    category: 'UI & ViewModel',
    language: 'xml',
    summary: 'WPF-UI Fluent Design single-screen dashboard with Obsidian/Neon Green palette, live QR code, Smart DNS, and Connected Devices grid.',
    content: mainWindowXamlRaw,
  },
  {
    path: 'NetBridge/Views/MainWindow.xaml.cs',
    category: 'UI & ViewModel',
    language: 'csharp',
    summary: 'FluentWindow code-behind intercepting close events to minimize safely to the System Tray.',
    content: mainWindowXamlCsRaw,
  },
  {
    path: 'NetBridge/App.xaml',
    category: 'UI & ViewModel',
    language: 'xml',
    summary: 'WPF-UI Dark theme dictionary, Obsidian & Neon Green palette resources, and value converters.',
    content: appXamlRaw,
  },
  {
    path: 'NetBridge/App.xaml.cs',
    category: 'UI & ViewModel',
    language: 'csharp',
    summary: 'Application startup wiring, System Tray lifecycle, and ProcessExit/SessionEnding emergency network recovery hooks.',
    content: appXamlCsRaw,
  },
  {
    path: 'NetBridge/Converters/ValueConverters.cs',
    category: 'UI & ViewModel',
    language: 'csharp',
    summary: 'XAML value converters for boolean, nullability, and ShareMode visibility bindings.',
    content: convertersRaw,
  },
  {
    path: 'NetBridge/.github/workflows/release.yml',
    category: 'CI/CD & Docs',
    language: 'yaml',
    summary: 'GitHub Actions workflow that fetches Wintun + tun2socks, publishes self-contained single-file NetBridge.exe, and creates a Release on tag push.',
    content: workflowRaw,
  },
  {
    path: 'NetBridge/Assets/README-ASSETS.txt',
    category: 'CI/CD & Docs',
    language: 'text',
    summary: 'Instructions for placing x64 wintun.dll and tun2socks.exe for local builds.',
    content: assetsReadmeRaw,
  },
  {
    path: 'NetBridge/README.md',
    category: 'CI/CD & Docs',
    language: 'markdown',
    summary: 'Repository overview and Windows 10/11 build instructions.',
    content: readmeRaw,
  },
];
