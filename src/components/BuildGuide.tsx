import { ArrowRight, ShieldCheck, Terminal, Wrench } from 'lucide-react';

export function BuildGuide() {
  return (
    <section className="mx-auto w-full max-w-[1100px] px-4 py-6 space-y-6">
      <div className="rounded-xl border border-[#30363D] bg-[#161B22] p-6">
        <h2 className="text-lg font-bold text-[#F0F6FC]">How NetBridge Routes Traffic on Windows 10/11</h2>
        <p className="mt-1 text-sm text-[#8B949E]">
          Architecture for adapter-less local proxies (V2Ray / Xray / sing-box / Clash / Hiddify) and kernel VPN adapters.
        </p>

        <div className="mt-5 grid grid-cols-1 gap-3 md:grid-cols-4">
          <div className="rounded-lg border border-[#30363D] bg-[#0D1117] p-4">
            <div className="text-xs font-semibold text-[#00E676]">01. Detect &amp; Probe</div>
            <p className="mt-1.5 text-xs leading-relaxed text-[#C9D1D9]">
              Scans Win32 TCP listener tables and active NICs, extracts real client icons, and probes outbound HTTP/SOCKS5 latency.
            </p>
          </div>
          <div className="rounded-lg border border-[#30363D] bg-[#0D1117] p-4">
            <div className="text-xs font-semibold text-[#00E676]">02. Wintun + tun2socks</div>
            <p className="mt-1.5 text-xs leading-relaxed text-[#C9D1D9]">
              Extracts embedded binaries to %TEMP%\NetBridge_imonz, creates NetBridge-TUN, and binds outbound sockets to your physical NIC.
            </p>
          </div>
          <div className="rounded-lg border border-[#30363D] bg-[#0D1117] p-4">
            <div className="text-xs font-semibold text-[#00E676]">03. WinRT + Windows ICS</div>
            <p className="mt-1.5 text-xs leading-relaxed text-[#C9D1D9]">
              Starts Mobile Hotspot via NetworkOperatorTetheringManager or selects Ethernet, bridges via HNetCfg.HNetShare, and injects Smart DNS &amp; MTU 1450.
            </p>
          </div>
          <div className="rounded-lg border border-[#30363D] bg-[#0D1117] p-4">
            <div className="text-xs font-semibold text-[#00E676]">04. Kill-Switch &amp; Recovery</div>
            <p className="mt-1.5 text-xs leading-relaxed text-[#C9D1D9]">
              Polls tunnel health every 1.5s, blocks IP leaks via Windows Firewall if VPN drops, and reverts all overrides on exit or crash recovery.
            </p>
          </div>
        </div>
      </div>

      <div className="grid grid-cols-1 gap-6 md:grid-cols-2">
        <div className="rounded-xl border border-[#30363D] bg-[#161B22] p-6">
          <div className="flex items-center gap-2 text-sm font-semibold text-[#F0F6FC]">
            <Terminal className="h-4 w-4 text-[#00E676]" />
            <span>Build Locally on Windows 10/11</span>
          </div>
          <ol className="mt-3 space-y-2.5 text-xs text-[#C9D1D9]">
            <li>1. Download the NetBridge ZIP from the top right button and extract it.</li>
            <li>2. Install the .NET 10 SDK (Windows x64).</li>
            <li>
              3. Place <code className="font-mono text-[#00E676]">wintun.dll</code> (amd64) and{' '}
              <code className="font-mono text-[#00E676]">tun2socks.exe</code> inside{' '}
              <code className="font-mono text-[#E6EDF3]">NetBridge/Assets/Native/</code>.
            </li>
            <li>4. Run the single-file publish command:</li>
          </ol>
          <pre className="mt-3 overflow-x-auto rounded-lg border border-[#30363D] bg-[#0D1117] p-3 font-mono text-[11px] text-[#00E676]">
            dotnet publish NetBridge/NetBridge.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true
          </pre>
        </div>

        <div className="rounded-xl border border-[#30363D] bg-[#161B22] p-6">
          <div className="flex items-center gap-2 text-sm font-semibold text-[#F0F6FC]">
            <Wrench className="h-4 w-4 text-[#00E676]" />
            <span>GitHub Actions Auto-Build (EXE)</span>
          </div>
          <p className="mt-3 text-xs leading-relaxed text-[#C9D1D9]">
            Extract the downloaded ZIP and push all root files (including{' '}
            <code className="font-mono text-[#00E676]">.github/workflows/release.yml</code> and{' '}
            <code className="font-mono text-[#E6EDF3]">NetBridge.sln</code>) to GitHub. Every push to{' '}
            <code className="font-mono text-[#E6EDF3]">main</code> or manual <strong>Run workflow</strong> click in the{' '}
            <strong>Actions</strong> tab fetches Wintun, tun2socks &amp; Dastkhat font and outputs{' '}
            <code className="font-mono text-[#E6EDF3]">NetBridge.exe</code> under Artifacts.
          </p>
          <pre className="mt-3 overflow-x-auto rounded-lg border border-[#30363D] bg-[#0D1117] p-3 font-mono text-[11px] text-[#E6EDF3]">
            {`git push origin main          # Builds NetBridge-win-x64 Artifact\ngit tag v1.0.0 && git push origin v1.0.0  # Also creates GitHub Release`}
          </pre>
          <div className="mt-3 flex items-center gap-2 text-xs text-[#8B949E]">
            <ShieldCheck className="h-4 w-4 text-[#00E676]" />
            <span>UAC elevation (requireAdministrator) is preconfigured in Properties/app.manifest.</span>
            <ArrowRight className="h-3.5 w-3.5" />
          </div>
        </div>
      </div>
    </section>
  );
}
