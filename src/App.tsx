import { useState } from 'react';
import JSZip from 'jszip';
import { Download } from 'lucide-react';
import { NETBRIDGE_FILES } from './data/netbridgeFiles';
import netbridgeIcoUrl from '../NetBridge/Assets/NetBridge.ico?url';
import { DashboardPreview } from './components/DashboardPreview';
import { SourceExplorer } from './components/SourceExplorer';
import { BuildGuide } from './components/BuildGuide';

type ActiveView = 'preview' | 'source' | 'guide';

export default function App() {
  const [activeView, setActiveView] = useState<ActiveView>('source');
  const [isZipping, setIsZipping] = useState(false);

  const handleDownloadZip = async () => {
    if (isZipping) return;
    setIsZipping(true);
    try {
      const zip = new JSZip();
      for (const file of NETBRIDGE_FILES) {
        zip.file(file.path, file.content);
      }
      const icoResp = await fetch(netbridgeIcoUrl);
      if (icoResp.ok) {
        zip.file('NetBridge/Assets/NetBridge.ico', await icoResp.arrayBuffer());
      }
      const blob = await zip.generateAsync({ type: 'blob' });
      const url = URL.createObjectURL(blob);
      const a = document.createElement('a');
      a.href = url;
      a.download = 'NetBridge-dotnet10-imonz.zip';
      document.body.appendChild(a);
      a.click();
      a.remove();
      URL.revokeObjectURL(url);
    } finally {
      setIsZipping(false);
    }
  };

  return (
    <div className="flex min-h-screen flex-col bg-[#0D1117] text-[#E6EDF3]">
      {/* Strict 3-Zone Top Bar */}
      <header className="border-b border-[#30363D] bg-[#0D1117]">
        <div className="mx-auto flex max-w-[1280px] items-center justify-between gap-8 px-6 py-4">
          <a
            href="#top"
            onClick={(e) => {
              e.preventDefault();
              setActiveView('preview');
            }}
            className="text-lg font-bold tracking-tight text-[#F0F6FC] whitespace-nowrap shrink-0"
          >
            NetBridge
          </a>

          <nav className="flex items-center gap-6 text-sm font-medium">
            <button
              type="button"
              onClick={() => setActiveView('source')}
              className={`whitespace-nowrap shrink-0 transition-colors ${
                activeView === 'source'
                  ? 'text-[#00E676] underline underline-offset-8'
                  : 'text-[#8B949E] hover:text-[#F0F6FC]'
              }`}
            >
              Source Code
            </button>
            <button
              type="button"
              onClick={() => setActiveView('preview')}
              className={`whitespace-nowrap shrink-0 transition-colors ${
                activeView === 'preview'
                  ? 'text-[#00E676] underline underline-offset-8'
                  : 'text-[#8B949E] hover:text-[#F0F6FC]'
              }`}
            >
              UI Preview
            </button>
            <button
              type="button"
              onClick={() => setActiveView('guide')}
              className={`whitespace-nowrap shrink-0 transition-colors ${
                activeView === 'guide'
                  ? 'text-[#00E676] underline underline-offset-8'
                  : 'text-[#8B949E] hover:text-[#F0F6FC]'
              }`}
            >
              Build Guide
            </button>
          </nav>

          <button
            type="button"
            onClick={handleDownloadZip}
            disabled={isZipping}
            className="inline-flex items-center gap-2 rounded-lg bg-[#00E676] px-4 py-2 text-xs font-bold text-[#0D1117] hover:bg-[#19EB85] transition-colors disabled:opacity-60 whitespace-nowrap shrink-0"
          >
            <Download className="h-3.5 w-3.5" />
            <span>{isZipping ? 'Packaging...' : 'Download Project'}</span>
          </button>
        </div>
      </header>

      <main className="flex-1">
        {activeView === 'source' && (
          <SourceExplorer onDownloadZip={handleDownloadZip} isZipping={isZipping} />
        )}
        {activeView === 'preview' && <DashboardPreview />}
        {activeView === 'guide' && <BuildGuide />}
      </main>

      <footer className="border-t border-[#30363D] px-6 py-4 text-xs text-[#8B949E]">
        <div className="mx-auto flex max-w-[1280px] flex-wrap items-center justify-between gap-3">
          <span>NetBridge · .NET 10 WPF + WinRT + ICS + Wintun &amp; tun2socks</span>
          <a
            href="https://imonz.ir"
            target="_blank"
            rel="noreferrer"
            className="text-[#00E676] hover:underline"
          >
            Developed by imonz · imonz.ir
          </a>
        </div>
      </footer>
    </div>
  );
}
