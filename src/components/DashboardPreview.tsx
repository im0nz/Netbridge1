import { useEffect, useState } from 'react';
import QRCode from 'qrcode';
import {
  Cable,
  CheckCircle2,
  Gamepad2,
  Languages,
  Lock,
  RefreshCw,
  Save,
  ShieldAlert,
  ShieldCheck,
  Wifi,
  AlertCircle,
} from 'lucide-react';

interface DemoSource {
  id: string;
  friendlyName: string;
  subtitle: string;
  kind: 'proxy' | 'vpn';
  verified: boolean;
  udpOk: boolean;
  latencyMs: number | null;
}

interface ThemeAccent {
  id: string;
  nameEn: string;
  nameFa: string;
  hex: string;
  dimHex: string;
}

const THEME_ACCENTS: ThemeAccent[] = [
  { id: 'green', nameEn: 'Terminal Green', nameFa: 'سبز ترمینال', hex: '#00E676', dimHex: '#132A1F' },
  { id: 'blue', nameEn: 'Cyber Blue', nameFa: 'آبی سایبری', hex: '#38BDF8', dimHex: '#10283A' },
  { id: 'amber', nameEn: 'Amber Gold', nameFa: 'طلایی کهربایی', hex: '#F59E0B', dimHex: '#2E220D' },
  { id: 'rose', nameEn: 'Crimson Rose', nameFa: 'سرخ رز', hex: '#FB7185', dimHex: '#31151E' },
  { id: 'violet', nameEn: 'Violet Pulse', nameFa: 'بنفش نئون', hex: '#A78BFA', dimHex: '#211A38' },
];

const DEMO_SOURCES: DemoSource[] = [
  {
    id: 'v2rayn',
    friendlyName: 'v2rayN',
    subtitle: 'Local SOCKS5 Proxy · 127.0.0.1:10808',
    kind: 'proxy',
    verified: true,
    udpOk: true,
    latencyMs: 64,
  },
  {
    id: 'wireguard',
    friendlyName: 'WireGuard',
    subtitle: 'VPN Tunnel · wg-gaming (10.66.66.2)',
    kind: 'vpn',
    verified: true,
    udpOk: true,
    latencyMs: 49,
  },
  {
    id: 'amnezia',
    friendlyName: 'AmneziaVPN',
    subtitle: 'VPN Tunnel · AmneziaWG (10.8.1.2)',
    kind: 'vpn',
    verified: true,
    udpOk: true,
    latencyMs: 58,
  },
  {
    id: 'singbox',
    friendlyName: 'sing-box',
    subtitle: 'Local SOCKS5 Proxy · 127.0.0.1:2080',
    kind: 'proxy',
    verified: true,
    udpOk: false,
    latencyMs: 72,
  },
  {
    id: 'openvpn',
    friendlyName: 'OpenVPN',
    subtitle: 'VPN Tunnel · TAP-Windows Adapter V9',
    kind: 'vpn',
    verified: false,
    udpOk: false,
    latencyMs: null,
  },
];

const DNS_PRESETS = [
  { id: 'electro', name: 'Electro', primary: '78.157.42.100', secondary: '78.157.42.101' },
  { id: '403', name: '403.online', primary: '10.202.10.202', secondary: '10.202.10.102' },
  { id: 'shecan', name: 'Shecan', primary: '178.22.122.100', secondary: '185.51.200.2' },
  { id: 'begzar', name: 'Begzar', primary: '185.55.225.25', secondary: '185.55.226.26' },
  { id: 'cloudflare', name: 'Cloudflare', primary: '1.1.1.1', secondary: '1.0.0.1' },
  { id: 'google', name: 'Google Public DNS', primary: '8.8.8.8', secondary: '8.8.4.4' },
  { id: 'custom', name: 'Custom DNS', primary: '', secondary: '' },
];

const LAN_ADAPTERS = [
  { id: 'eth1', name: 'Ethernet (Realtek PCIe 2.5GbE)', statusEn: 'Cable Connected', statusFa: 'کابل متصل' },
  { id: 'eth2', name: 'USB-C Gigabit Adapter', statusEn: 'Unplugged', statusFa: 'کابل قطع' },
];

const COPY = {
  en: {
    byImonz: 'by imonz',
    previewLabel: 'v1.0.10 · Simple & Advanced Modes · Vazirmatn UI',
    modeSimple: 'Simple',
    modeAdvanced: 'Advanced',
    simpleHint: 'Simple Mode: Pick your VPN/Proxy, choose Wi-Fi or LAN, and click Start Sharing. Safe defaults (Kill-Switch & IPv6 Guard) stay active automatically.',
    consoleMode: 'Console Mode',
    killSwitch: 'Kill-Switch',
    simDrop: 'Simulate VPN Drop',
    quickPreset: 'Quick Preset:',
    savePreset: 'Save Preset',
    ipv6Guard: 'IPv6 Leak Guard',
    startWin: 'Start with Windows',
    srcTitle: '1. VPN / Proxy Source (40+ & Generic)',
    srcSub: 'Any active tunnel adapter or local SOCKS5/HTTP proxy',
    refresh: 'Refresh',
    offline: 'Offline',
    dstTitle: '2. Destination',
    dstTitleAdv: '2. Destination & Smart DNS',
    dstSub: 'Bridge via Mobile Hotspot or Ethernet LAN cable',
    hotspot: 'Wi-Fi Hotspot',
    lan: 'LAN Cable',
    ssid: 'Hotspot SSID',
    pass: 'Hotspot Password (min 8 chars)',
    band: 'Wi-Fi Band',
    scanQr: 'Scan to Connect',
    ethPort: 'Target Physical Ethernet Port',
    lanHint: 'Bridges the selected VPN directly to your PS5, Xbox, or Router via Ethernet ICS.',
    smartDns: 'Smart DNS Preset (Applied to Shared Interface)',
    startBtn: 'START SHARING',
    stopBtn: 'STOP SHARING',
    ksBtn: 'VPN DROPPED (KILL-SWITCH ENGAGED) — CLICK TO STOP',
    clientsTitle: 'Connected Devices',
    clientsEmpty: 'Start sharing to monitor connected Wi-Fi Hotspot or LAN devices and live throughput.',
    colDevice: 'Device',
    colIp: 'IP Address',
    colMac: 'MAC Address',
    colDown: 'Down (Mbps)',
    colUp: 'Up (Mbps)',
    footerBrand: 'Developed by imonz | imonz.ir',
  },
  fa: {
    byImonz: 'ساخته شده توسط imonz',
    previewLabel: 'نسخه ۱.۰.۱۰ · حالت ساده و پیشرفته · فونت وزیرمتن',
    modeSimple: 'ساده',
    modeAdvanced: 'پیشرفته',
    simpleHint: 'حالت ساده: فقط VPN یا پروکسی و روش اشتراک (وای‌فای یا کابل) را انتخاب کرده و دکمه شروع را بزنید؛ کیل‌سوئیچ و ضدنشت IPv6 به‌صورت خودکار فعال هستند.',
    consoleMode: 'حالت کنسول',
    killSwitch: 'کیل‌سوئیچ',
    simDrop: 'شبیه‌سازی قطع VPN',
    quickPreset: 'پروفایل سریع:',
    savePreset: 'ذخیره پروفایل',
    ipv6Guard: 'ضد نشت IPv6',
    startWin: 'اجرا همراه ویندوز',
    srcTitle: '۱. منبع VPN یا پروکسی (شناسایی هوشمند همه برنامه‌ها)',
    srcSub: 'شناسایی خودکار تمام آداپتورهای VPN و پروکسی‌های محلی SOCKS5/HTTP',
    refresh: 'بروزرسانی',
    offline: 'آفلاین',
    dstTitle: '۲. خروجی اشتراک',
    dstTitleAdv: '۲. خروجی اشتراک و DNS هوشمند',
    dstSub: 'اشتراک از طریق هات‌اسپات وای‌فای یا کابل شبکه LAN',
    hotspot: 'هات‌اسپات وای‌فای',
    lan: 'کابل شبکه (LAN)',
    ssid: 'نام وای‌فای (SSID)',
    pass: 'رمز عبور (حداقل ۸ کاراکتر)',
    band: 'باند فرکانسی وای‌فای',
    scanQr: 'اسکن برای اتصال',
    ethPort: 'پورت شبکه (Ethernet) مقصد',
    lanHint: 'اتصال مستقیم VPN انتخاب‌شده به PS5، Xbox یا روتر از طریق کابل شبکه.',
    smartDns: 'انتخابگر Smart DNS (اعمال روی کارت شبکه اشتراکی)',
    startBtn: 'شروع اشتراک‌گذاری',
    stopBtn: 'توقف اشتراک‌گذاری',
    ksBtn: 'VPN قطع شد (کیل‌سوئیچ فعال) — کلیک برای توقف',
    clientsTitle: 'دستگاه‌های متصل',
    clientsEmpty: 'برای مشاهده دستگاه‌های متصل و سرعت لحظه‌ای، اشتراک‌گذاری را شروع کنید.',
    colDevice: 'نام دستگاه',
    colIp: 'آدرس IP',
    colMac: 'آدرس MAC',
    colDown: 'دانلود (Mbps)',
    colUp: 'آپلود (Mbps)',
    footerBrand: 'توسعه توسط imonz | imonz.ir',
  },
} as const;

export function DashboardPreview() {
  const [lang, setLang] = useState<'en' | 'fa'>('fa');
  const [uiMode, setUiMode] = useState<'simple' | 'advanced'>('simple');
  const [accentId, setAccentId] = useState<string>('green');
  const [sources, setSources] = useState<DemoSource[]>(DEMO_SOURCES);
  const [selectedSourceId, setSelectedSourceId] = useState<string>('v2rayn');
  const [isRefreshing, setIsRefreshing] = useState(false);

  const [shareMode, setShareMode] = useState<'hotspot' | 'lan'>('hotspot');
  const [hotspotBand, setHotspotBand] = useState<'auto' | '5ghz' | '2.4ghz'>('5ghz');
  const [ssid, setSsid] = useState('NetBridge_5G');
  const [password, setPassword] = useState('imonz1234');
  const [selectedLanId, setSelectedLanId] = useState('eth1');
  const [dnsId, setDnsId] = useState('electro');
  const [customDns1, setCustomDns1] = useState('1.1.1.1');
  const [customDns2, setCustomDns2] = useState('1.0.0.1');

  const [consoleMode, setConsoleMode] = useState(true);
  const [killSwitch, setKillSwitch] = useState(true);
  const [ipv6LeakGuard, setIpv6LeakGuard] = useState(true);
  const [startWithWindows, setStartWithWindows] = useState(false);

  const [sharingState, setSharingState] = useState<'idle' | 'active' | 'killswitch'>('idle');
  const [qrDataUrl, setQrDataUrl] = useState<string>('');
  const [presetSavedNotice, setPresetSavedNotice] = useState<string | null>(null);
  const [downMbps, setDownMbps] = useState(0);
  const [upMbps, setUpMbps] = useState(0);

  const t = COPY[lang];
  const accent = THEME_ACCENTS.find((a) => a.id === accentId) ?? THEME_ACCENTS[0];
  const selectedSource = sources.find((s) => s.id === selectedSourceId) ?? sources[0];
  const selectedDns = DNS_PRESETS.find((d) => d.id === dnsId) ?? DNS_PRESETS[0];
  const canEdit = sharingState === 'idle';
  const isAdvanced = uiMode === 'advanced';

  useEffect(() => {
    const escapeField = (v: string) =>
      v.replace(/\\/g, '\\\\').replace(/;/g, '\\;').replace(/,/g, '\\,').replace(/:/g, '\\:');
    const payload = `WIFI:T:WPA;S:${escapeField(ssid)};P:${escapeField(password)};;`;
    QRCode.toDataURL(payload, {
      width: 120,
      margin: 1,
      color: { dark: accent.hex, light: '#161B22' },
    })
      .then(setQrDataUrl)
      .catch(() => setQrDataUrl(''));
  }, [ssid, password, accent.hex]);

  useEffect(() => {
    if (sharingState !== 'active') {
      setDownMbps(0);
      setUpMbps(0);
      return;
    }
    const id = window.setInterval(() => {
      setDownMbps(Number((18.4 + Math.random() * 14.2).toFixed(2)));
      setUpMbps(Number((4.1 + Math.random() * 3.8).toFixed(2)));
    }, 1500);
    return () => window.clearInterval(id);
  }, [sharingState]);

  const handleRefresh = () => {
    if (!canEdit) return;
    setIsRefreshing(true);
    window.setTimeout(() => {
      setSources((prev) =>
        prev.map((s) => (s.id === 'openvpn' ? { ...s, verified: true, udpOk: true, latencyMs: 88 } : s))
      );
      setIsRefreshing(false);
    }, 450);
  };

  const handleToggleShare = () => {
    if (sharingState !== 'idle') {
      setSharingState('idle');
      return;
    }
    if (!selectedSource.verified) return;
    if (shareMode === 'hotspot' && (ssid.trim().length === 0 || password.length < 8)) return;
    setSharingState('active');
  };

  const handleSavePreset = () => {
    setPresetSavedNotice(
      lang === 'fa'
        ? `پروفایل «${ssid} (${selectedDns.name})» ذخیره شد`
        : `Saved "${ssid} (${selectedDns.name})"`
    );
    window.setTimeout(() => setPresetSavedNotice(null), 2400);
  };

  const activeClients =
    sharingState === 'active'
      ? [
          { host: 'PlayStation-5', ip: '192.168.137.42', mac: 'A8:E5:44:1B:9C:02', down: downMbps, up: upMbps },
          {
            host: 'iPhone-16-Pro',
            ip: '192.168.137.108',
            mac: 'D4:61:9D:7E:21:F0',
            down: Number((downMbps * 0.18).toFixed(2)),
            up: Number((upMbps * 0.2).toFixed(2)),
          },
        ]
      : [];

  return (
    <section className="mx-auto w-full max-w-[1140px] px-4 py-6" dir={lang === 'fa' ? 'rtl' : 'ltr'}>
      <div className="overflow-hidden rounded-xl border border-[#30363D] bg-[#0D1117]">
        {/* Desktop Window Header */}
        <div className="flex flex-wrap items-center justify-between gap-4 border-b border-[#30363D] px-5 py-3.5">
          <div className="flex items-center gap-3">
            <div
              className="flex h-9 w-9 items-center justify-center rounded-lg border"
              style={{ borderColor: accent.hex, backgroundColor: accent.dimHex, color: accent.hex }}
            >
              <Wifi className="h-5 w-5" />
            </div>
            <div>
              <div className="flex items-center gap-2">
                <span className="text-base font-bold tracking-tight text-[#F0F6FC]">NetBridge</span>
                <span className="text-xs font-medium" style={{ color: accent.hex }}>
                  {t.byImonz}
                </span>
              </div>
              <p className="text-xs text-[#8B949E] tabular-nums">{t.previewLabel}</p>
            </div>
          </div>

          <div className="flex flex-wrap items-center gap-2">
            {/* Simple / Advanced Switcher */}
            <div className="flex items-center gap-1 rounded-lg border border-[#30363D] bg-[#161B22] p-1">
              <button
                type="button"
                onClick={() => setUiMode('simple')}
                style={!isAdvanced ? { backgroundColor: accent.hex, color: '#0D1117' } : undefined}
                className={`rounded-md px-3 py-1 text-xs font-semibold transition-colors whitespace-nowrap shrink-0 ${
                  !isAdvanced ? '' : 'text-[#8B949E] hover:text-[#F0F6FC]'
                }`}
              >
                {t.modeSimple}
              </button>
              <button
                type="button"
                onClick={() => setUiMode('advanced')}
                style={isAdvanced ? { backgroundColor: accent.hex, color: '#0D1117' } : undefined}
                className={`rounded-md px-3 py-1 text-xs font-semibold transition-colors whitespace-nowrap shrink-0 ${
                  isAdvanced ? '' : 'text-[#8B949E] hover:text-[#F0F6FC]'
                }`}
              >
                {t.modeAdvanced}
              </button>
            </div>

            {/* 5 Theme Color Swatches */}
            <div className="flex items-center gap-1.5 rounded-lg border border-[#30363D] bg-[#161B22] px-2.5 py-1.5">
              {THEME_ACCENTS.map((item) => (
                <button
                  key={item.id}
                  type="button"
                  title={lang === 'fa' ? item.nameFa : item.nameEn}
                  onClick={() => setAccentId(item.id)}
                  className={`h-4 w-4 rounded-full border transition-transform ${
                    item.id === accent.id ? 'scale-110 border-white' : 'border-transparent opacity-75 hover:opacity-100'
                  }`}
                  style={{ backgroundColor: item.hex }}
                />
              ))}
            </div>

            {isAdvanced && (
              <>
                <button
                  type="button"
                  onClick={() => canEdit && setConsoleMode((v) => !v)}
                  disabled={!canEdit}
                  style={
                    consoleMode
                      ? { borderColor: accent.hex, backgroundColor: accent.dimHex, color: accent.hex }
                      : undefined
                  }
                  className={`flex items-center gap-1.5 rounded-lg border px-2.5 py-1.5 text-xs font-medium transition-colors whitespace-nowrap shrink-0 ${
                    consoleMode ? '' : 'border-[#30363D] bg-[#161B22] text-[#8B949E]'
                  } disabled:opacity-60`}
                >
                  <Gamepad2 className="h-3.5 w-3.5" />
                  <span>{t.consoleMode}</span>
                </button>

                <button
                  type="button"
                  onClick={() => setKillSwitch((v) => !v)}
                  style={
                    killSwitch
                      ? { borderColor: accent.hex, backgroundColor: accent.dimHex, color: accent.hex }
                      : undefined
                  }
                  className={`flex items-center gap-1.5 rounded-lg border px-2.5 py-1.5 text-xs font-medium transition-colors whitespace-nowrap shrink-0 ${
                    killSwitch ? '' : 'border-[#30363D] bg-[#161B22] text-[#8B949E]'
                  }`}
                >
                  <ShieldCheck className="h-3.5 w-3.5" />
                  <span>{t.killSwitch}</span>
                </button>
              </>
            )}

            <button
              type="button"
              onClick={() => setLang((l) => (l === 'en' ? 'fa' : 'en'))}
              className="flex items-center gap-1.5 rounded-lg border border-[#30363D] bg-[#161B22] px-3 py-1.5 text-xs font-semibold text-[#F0F6FC] transition-colors whitespace-nowrap shrink-0"
            >
              <Languages className="h-3.5 w-3.5" style={{ color: accent.hex }} />
              <span>{lang === 'en' ? 'فارسی' : 'EN'}</span>
            </button>

            {sharingState === 'active' && killSwitch && isAdvanced && (
              <button
                type="button"
                onClick={() => setSharingState('killswitch')}
                className="flex items-center gap-1.5 rounded-lg border border-[#F85149]/50 bg-[#2C1618] px-3 py-1.5 text-xs font-medium text-[#F85149] hover:bg-[#3A1B1E] transition-colors whitespace-nowrap shrink-0"
              >
                <ShieldAlert className="h-3.5 w-3.5" />
                <span>{t.simDrop}</span>
              </button>
            )}
          </div>
        </div>

        {/* Mode Intro / Advanced Preset Row */}
        {!isAdvanced ? (
          <div
            className="border-b border-[#30363D]/70 px-5 py-2.5 text-xs text-[#E6EDF3]"
            style={{ backgroundColor: accent.dimHex }}
          >
            {t.simpleHint}
          </div>
        ) : (
          <div className="flex flex-wrap items-center justify-between gap-3 border-b border-[#30363D]/70 bg-[#161B22]/40 px-5 py-2.5 text-xs">
            <div className="flex flex-wrap items-center gap-2.5">
              <span className="text-[#8B949E]">{t.quickPreset}</span>
              <select
                disabled={!canEdit}
                defaultValue="gaming"
                onChange={(e) => {
                  if (e.target.value === 'gaming') {
                    setShareMode('hotspot');
                    setHotspotBand('5ghz');
                    setSsid('NetBridge_5G');
                    setDnsId('electro');
                    setConsoleMode(true);
                  } else {
                    setShareMode('lan');
                    setDnsId('shecan');
                    setConsoleMode(true);
                  }
                }}
                className="rounded-md border border-[#30363D] bg-[#0D1117] px-2.5 py-1 text-xs text-[#E6EDF3] focus:outline-none"
              >
                <option value="gaming">PS5 / Gaming Hotspot (5 GHz · Electro DNS)</option>
                <option value="lan-dev">Ethernet LAN Bridge (Shecan DNS)</option>
              </select>
              <button
                type="button"
                onClick={handleSavePreset}
                className="inline-flex items-center gap-1.5 rounded-md border border-[#30363D] bg-[#161B22] px-2.5 py-1 text-xs font-medium text-[#E6EDF3] hover:border-[#8B949E] transition-colors whitespace-nowrap shrink-0"
              >
                <Save className="h-3.5 w-3.5" />
                <span>{t.savePreset}</span>
              </button>
              {presetSavedNotice && <span style={{ color: accent.hex }}>{presetSavedNotice}</span>}
            </div>

            <div className="flex flex-wrap items-center gap-4">
              <label className="flex cursor-pointer items-center gap-2 text-[#C9D1D9]">
                <input
                  type="checkbox"
                  checked={ipv6LeakGuard}
                  disabled={!canEdit}
                  onChange={(e) => setIpv6LeakGuard(e.target.checked)}
                  style={{ accentColor: accent.hex }}
                />
                <span>{t.ipv6Guard}</span>
              </label>
              <label className="flex cursor-pointer items-center gap-2 text-[#C9D1D9]">
                <input
                  type="checkbox"
                  checked={startWithWindows}
                  onChange={(e) => setStartWithWindows(e.target.checked)}
                  style={{ accentColor: accent.hex }}
                />
                <span>{t.startWin}</span>
              </label>
            </div>
          </div>
        )}

        {/* Main 2-Column Dashboard */}
        <div className="grid grid-cols-1 gap-4 p-5 lg:grid-cols-12">
          {/* Source Card */}
          <div className="rounded-xl border border-[#30363D] bg-[#161B22] p-4 lg:col-span-5">
            <div className="mb-3 flex items-start justify-between gap-3">
              <div>
                <h2 className="text-sm font-semibold text-[#F0F6FC]">{t.srcTitle}</h2>
                <p className="text-xs text-[#8B949E]">{t.srcSub}</p>
              </div>
              <button
                type="button"
                onClick={handleRefresh}
                disabled={!canEdit}
                className="inline-flex items-center gap-1.5 rounded-lg border border-[#30363D] bg-[#0D1117] px-3 py-1.5 text-xs font-medium text-[#E6EDF3] hover:border-[#8B949E] disabled:opacity-50 whitespace-nowrap shrink-0"
              >
                <RefreshCw
                  className={`h-3.5 w-3.5 ${isRefreshing ? 'animate-spin' : ''}`}
                  style={isRefreshing ? { color: accent.hex } : undefined}
                />
                <span>{t.refresh}</span>
              </button>
            </div>

            <div className="space-y-2">
              {sources.map((src) => {
                const isSelected = src.id === selectedSourceId;
                return (
                  <button
                    key={src.id}
                    type="button"
                    disabled={!canEdit}
                    onClick={() => setSelectedSourceId(src.id)}
                    style={isSelected ? { borderColor: accent.hex } : undefined}
                    className={`flex w-full items-center justify-between gap-3 rounded-lg border p-3 text-start transition-colors ${
                      isSelected ? 'bg-[#0D1117]' : 'border-[#30363D] bg-[#0D1117]/60 hover:border-[#8B949E]/60'
                    } disabled:cursor-not-allowed`}
                  >
                    <div className="flex min-w-0 items-center gap-3">
                      <div
                        className="flex h-8 w-8 shrink-0 items-center justify-center rounded-md border border-[#30363D] bg-[#161B22]"
                        style={{ color: accent.hex }}
                      >
                        <Lock className="h-4 w-4" />
                      </div>
                      <div className="min-w-0">
                        <p className="truncate text-xs font-semibold text-[#F0F6FC]">{src.friendlyName}</p>
                        <p className="truncate text-[11px] text-[#8B949E] font-mono" dir="ltr">
                          {src.subtitle}
                        </p>
                      </div>
                    </div>

                    <div className="shrink-0 text-end" dir="ltr">
                      {src.verified ? (
                        <div className="flex flex-col items-end">
                          <span
                            className="inline-flex items-center gap-1 text-[11px] font-medium font-mono tabular-nums"
                            style={{ color: accent.hex }}
                          >
                            <CheckCircle2 className="h-3.5 w-3.5" />
                            <span>{src.latencyMs} ms</span>
                          </span>
                          {isAdvanced && (
                            <span className={`text-[10px] font-mono ${src.udpOk ? 'text-[#58A6FF]' : 'text-[#D29922]'}`}>
                              {src.udpOk ? 'UDP OK' : 'TCP Only'}
                            </span>
                          )}
                        </div>
                      ) : (
                        <span className="inline-flex items-center gap-1 text-[11px] font-medium text-[#F85149]">
                          <AlertCircle className="h-3.5 w-3.5" />
                          <span>{t.offline}</span>
                        </span>
                      )}
                    </div>
                  </button>
                );
              })}
            </div>
          </div>

          {/* Destination Card */}
          <div className="rounded-xl border border-[#30363D] bg-[#161B22] p-4 lg:col-span-7">
            <div className="mb-3 flex flex-wrap items-start justify-between gap-3">
              <div>
                <h2 className="text-sm font-semibold text-[#F0F6FC]">
                  {isAdvanced ? t.dstTitleAdv : t.dstTitle}
                </h2>
                <p className="text-xs text-[#8B949E]">{t.dstSub}</p>
              </div>

              <div className="flex items-center gap-1 rounded-lg border border-[#30363D] bg-[#0D1117] p-1">
                <button
                  type="button"
                  disabled={!canEdit}
                  onClick={() => setShareMode('hotspot')}
                  style={shareMode === 'hotspot' ? { backgroundColor: accent.hex, color: '#0D1117' } : undefined}
                  className={`inline-flex items-center gap-1.5 rounded-md px-3 py-1 text-xs font-medium transition-colors whitespace-nowrap shrink-0 ${
                    shareMode === 'hotspot' ? '' : 'text-[#8B949E] hover:text-[#E6EDF3]'
                  }`}
                >
                  <Wifi className="h-3.5 w-3.5" />
                  <span>{t.hotspot}</span>
                </button>
                <button
                  type="button"
                  disabled={!canEdit}
                  onClick={() => setShareMode('lan')}
                  style={shareMode === 'lan' ? { backgroundColor: accent.hex, color: '#0D1117' } : undefined}
                  className={`inline-flex items-center gap-1.5 rounded-md px-3 py-1 text-xs font-medium transition-colors whitespace-nowrap shrink-0 ${
                    shareMode === 'lan' ? '' : 'text-[#8B949E] hover:text-[#E6EDF3]'
                  }`}
                >
                  <Cable className="h-3.5 w-3.5" />
                  <span>{t.lan}</span>
                </button>
              </div>
            </div>

            {shareMode === 'hotspot' ? (
              <div className="mb-3.5 flex flex-col gap-4 sm:flex-row sm:items-center">
                <div className="flex-1 space-y-2.5">
                  <div>
                    <label className="mb-1 block text-[11px] text-[#8B949E]">{t.ssid}</label>
                    <input
                      type="text"
                      dir="ltr"
                      value={ssid}
                      disabled={!canEdit}
                      onChange={(e) => setSsid(e.target.value)}
                      className="w-full rounded-lg border border-[#30363D] bg-[#0D1117] px-3 py-2 text-xs text-[#F0F6FC] focus:outline-none disabled:opacity-60"
                    />
                  </div>
                  <div className={`grid grid-cols-1 gap-2.5 ${isAdvanced ? 'sm:grid-cols-2' : ''}`}>
                    <div>
                      <label className="mb-1 block text-[11px] text-[#8B949E]">{t.pass}</label>
                      <input
                        type="text"
                        dir="ltr"
                        value={password}
                        disabled={!canEdit}
                        onChange={(e) => setPassword(e.target.value)}
                        className="w-full rounded-lg border border-[#30363D] bg-[#0D1117] px-3 py-2 text-xs font-mono text-[#F0F6FC] focus:outline-none disabled:opacity-60"
                      />
                    </div>
                    {isAdvanced && (
                      <div>
                        <label className="mb-1 block text-[11px] text-[#8B949E]">{t.band}</label>
                        <select
                          value={hotspotBand}
                          disabled={!canEdit}
                          onChange={(e) => setHotspotBand(e.target.value as 'auto' | '5ghz' | '2.4ghz')}
                          className="w-full rounded-lg border border-[#30363D] bg-[#0D1117] px-3 py-2 text-xs text-[#F0F6FC] focus:outline-none"
                        >
                          <option value="auto">{lang === 'fa' ? 'خودکار (Auto)' : 'Auto'}</option>
                          <option value="5ghz">{lang === 'fa' ? '۵ گیگاهرتز (PS5 / پرسرعت)' : '5 GHz (PS5 / Fast)'}</option>
                          <option value="2.4ghz">{lang === 'fa' ? '۲.۴ گیگاهرتز (برد بیشتر)' : '2.4 GHz (Range)'}</option>
                        </select>
                      </div>
                    )}
                  </div>
                </div>

                <div className="flex shrink-0 flex-col items-center rounded-lg border border-[#30363D] bg-[#0D1117] p-2.5">
                  {qrDataUrl ? (
                    <img
                      src={qrDataUrl}
                      alt="Wi-Fi Hotspot QR Code"
                      referrerPolicy="no-referrer"
                      className="h-[104px] w-[104px] rounded [image-rendering:pixelated]"
                    />
                  ) : (
                    <div className="h-[104px] w-[104px] rounded bg-[#161B22]" />
                  )}
                  <span className="mt-1.5 text-[10px] text-[#8B949E]">{t.scanQr}</span>
                </div>
              </div>
            ) : (
              <div className="mb-3.5 space-y-2">
                <label className="block text-[11px] text-[#8B949E]">{t.ethPort}</label>
                <select
                  value={selectedLanId}
                  disabled={!canEdit}
                  onChange={(e) => setSelectedLanId(e.target.value)}
                  className="w-full rounded-lg border border-[#30363D] bg-[#0D1117] px-3 py-2 text-xs text-[#F0F6FC] focus:outline-none"
                >
                  {LAN_ADAPTERS.map((a) => (
                    <option key={a.id} value={a.id}>
                      {a.name} — {lang === 'fa' ? a.statusFa : a.statusEn}
                    </option>
                  ))}
                </select>
                <p className="text-[11px] text-[#8B949E]">{t.lanHint}</p>
              </div>
            )}

            {isAdvanced && (
              <div className="space-y-2">
                <label className="block text-[11px] text-[#8B949E]">{t.smartDns}</label>
                <select
                  value={dnsId}
                  disabled={!canEdit}
                  onChange={(e) => setDnsId(e.target.value)}
                  className="w-full rounded-lg border border-[#30363D] bg-[#0D1117] px-3 py-2 text-xs text-[#F0F6FC] focus:outline-none"
                >
                  {DNS_PRESETS.map((preset) => (
                    <option key={preset.id} value={preset.id}>
                      {preset.name} {preset.primary ? `(${preset.primary} / ${preset.secondary})` : ''}
                    </option>
                  ))}
                </select>

                {dnsId === 'custom' && (
                  <div className="grid grid-cols-2 gap-2.5 pt-1" dir="ltr">
                    <input
                      type="text"
                      value={customDns1}
                      disabled={!canEdit}
                      onChange={(e) => setCustomDns1(e.target.value)}
                      placeholder="Primary DNS"
                      className="rounded-lg border border-[#30363D] bg-[#0D1117] px-3 py-1.5 text-xs font-mono text-[#F0F6FC] focus:outline-none"
                    />
                    <input
                      type="text"
                      value={customDns2}
                      disabled={!canEdit}
                      onChange={(e) => setCustomDns2(e.target.value)}
                      placeholder="Secondary DNS"
                      className="rounded-lg border border-[#30363D] bg-[#0D1117] px-3 py-1.5 text-xs font-mono text-[#F0F6FC] focus:outline-none"
                    />
                  </div>
                )}
              </div>
            )}
          </div>

          {/* Primary Action Button */}
          <div className="lg:col-span-12">
            <button
              type="button"
              onClick={handleToggleShare}
              disabled={sharingState === 'idle' && !selectedSource.verified}
              style={
                sharingState === 'killswitch'
                  ? { backgroundColor: '#F85149', color: '#FFFFFF' }
                  : sharingState === 'active'
                  ? { backgroundColor: '#161B22', borderColor: accent.hex, color: accent.hex }
                  : { backgroundColor: accent.hex, color: '#0D1117' }
              }
              className="w-full rounded-xl border border-transparent py-3.5 text-sm font-bold tracking-wide transition-colors disabled:cursor-not-allowed disabled:opacity-40"
            >
              {sharingState === 'killswitch'
                ? t.ksBtn
                : sharingState === 'active'
                ? t.stopBtn
                : t.startBtn}
            </button>

            <p className="mt-2 text-center text-xs text-[#C9D1D9]">
              {sharingState === 'killswitch'
                ? lang === 'fa'
                  ? `کیل‌سوئیچ ترافیک اشتراکی را مسدود کرد زیرا ${selectedSource.friendlyName} قطع شد. IP واقعی شما محافظت شد.`
                  : `Kill-Switch blocked all ICS traffic because ${selectedSource.friendlyName} dropped. Real IP protected.`
                : sharingState === 'active'
                ? lang === 'fa'
                  ? `در حال اشتراک ${selectedSource.friendlyName} روی ${
                      shareMode === 'hotspot' ? `وای‌فای "${ssid}"` : 'کابل LAN'
                    }`
                  : `Bridging ${selectedSource.friendlyName} to ${
                      shareMode === 'hotspot' ? `Wi-Fi "${ssid}"` : 'LAN Ethernet'
                    }`
                : selectedSource.verified
                ? lang === 'fa'
                  ? `${selectedSource.friendlyName} تایید شد (${selectedSource.latencyMs} ms) — آماده اشتراک‌گذاری.`
                  : `${selectedSource.friendlyName} verified (${selectedSource.latencyMs} ms) — ready to bridge.`
                : lang === 'fa'
                ? 'منبع انتخابی تست اتصال را رد کرد. لطفا بروزرسانی یا منبع دیگری انتخاب کنید.'
                : 'Selected source failed connectivity probe. Click Refresh or choose a verified source.'}
            </p>
          </div>

          {/* Connected Devices Footer Card (Advanced Mode Only) */}
          {isAdvanced && (
            <div className="rounded-xl border border-[#30363D] bg-[#161B22] p-4 lg:col-span-12">
              <div className="mb-3 flex items-center justify-between">
                <h3 className="text-xs font-semibold text-[#F0F6FC]">{t.clientsTitle}</h3>
                <div className="flex items-center gap-4 text-xs font-mono tabular-nums" dir="ltr">
                  <span style={{ color: accent.hex }}>↓ {downMbps.toFixed(2)} Mbps</span>
                  <span className="text-[#58A6FF]">↑ {upMbps.toFixed(2)} Mbps</span>
                </div>
              </div>

              {activeClients.length === 0 ? (
                <p className="py-3 text-center text-xs text-[#8B949E]">{t.clientsEmpty}</p>
              ) : (
                <div className="overflow-x-auto">
                  <table className="w-full text-start text-xs">
                    <thead className="border-b border-[#30363D] text-[#8B949E]">
                      <tr>
                        <th className="py-2 font-medium text-start">{t.colDevice}</th>
                        <th className="py-2 font-medium text-start">{t.colIp}</th>
                        <th className="py-2 font-medium text-start">{t.colMac}</th>
                        <th className="py-2 text-end font-medium">{t.colDown}</th>
                        <th className="py-2 text-end font-medium">{t.colUp}</th>
                      </tr>
                    </thead>
                    <tbody className="divide-y divide-[#30363D]/50 font-mono tabular-nums">
                      {activeClients.map((c) => (
                        <tr key={c.mac} className="text-[#E6EDF3]">
                          <td className="py-2 font-sans font-medium">{c.host}</td>
                          <td className="py-2" dir="ltr">{c.ip}</td>
                          <td className="py-2 text-[#8B949E]" dir="ltr">{c.mac}</td>
                          <td className="py-2 text-end" style={{ color: accent.hex }} dir="ltr">
                            {c.down.toFixed(2)}
                          </td>
                          <td className="py-2 text-end text-[#58A6FF]" dir="ltr">
                            {c.up.toFixed(2)}
                          </td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              )}
            </div>
          )}
        </div>

        {/* Window Footer */}
        <div className="flex flex-wrap items-center justify-between gap-2 border-t border-[#30363D] px-5 py-2.5 text-[11px] text-[#8B949E]">
          <span>Wintun + tun2socks + WinRT TetheringManager + Windows ICS</span>
          <a
            href="https://imonz.ir"
            target="_blank"
            rel="noreferrer"
            className="font-medium hover:underline"
            style={{ color: accent.hex }}
          >
            {t.footerBrand}
          </a>
        </div>
      </div>
    </section>
  );
}
