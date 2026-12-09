import { useState } from 'react';
import { Check, Copy, Download, FileCode2, FolderTree } from 'lucide-react';
import { NETBRIDGE_FILES, ProjectFileEntry } from '../data/netbridgeFiles';

interface SourceExplorerProps {
  onDownloadZip: () => void;
  isZipping: boolean;
}

export function SourceExplorer({ onDownloadZip, isZipping }: SourceExplorerProps) {
  const [selectedPath, setSelectedPath] = useState<string>(NETBRIDGE_FILES[0].path);
  const [copied, setCopied] = useState(false);

  const selectedFile: ProjectFileEntry =
    NETBRIDGE_FILES.find((f) => f.path === selectedPath) ?? NETBRIDGE_FILES[0];

  const categories: Array<ProjectFileEntry['category']> = [
    'Project',
    'Services',
    'UI & ViewModel',
    'CI/CD & Docs',
  ];

  const handleCopy = async () => {
    try {
      await navigator.clipboard.writeText(selectedFile.content);
      setCopied(true);
      window.setTimeout(() => setCopied(false), 1800);
    } catch {
      // Clipboard API restricted fallback
    }
  };

  return (
    <section className="mx-auto w-full max-w-[1280px] px-4 py-6">
      <div className="mb-4 flex flex-wrap items-center justify-between gap-3">
        <div>
          <h2 className="text-lg font-bold text-[#F0F6FC]">Complete .NET 10 WPF Source Tree</h2>
          <p className="text-xs text-[#8B949E]">
            {NETBRIDGE_FILES.length} production files · Zero placeholders · Ready for dotnet publish &amp; GitHub Actions
          </p>
        </div>

        <button
          type="button"
          onClick={onDownloadZip}
          disabled={isZipping}
          className="inline-flex items-center gap-2 rounded-lg bg-[#00E676] px-4 py-2 text-xs font-bold text-[#0D1117] hover:bg-[#19EB85] transition-colors disabled:opacity-60 whitespace-nowrap shrink-0"
        >
          <Download className="h-4 w-4" />
          <span>{isZipping ? 'Packaging ZIP...' : 'Download NetBridge (.zip)'}</span>
        </button>
      </div>

      <div className="grid grid-cols-1 overflow-hidden rounded-xl border border-[#30363D] bg-[#161B22] lg:grid-cols-12">
        {/* Sidebar Tree */}
        <aside className="border-b border-[#30363D] bg-[#0D1117] p-3 lg:col-span-4 lg:border-r lg:border-b-0 xl:col-span-3">
          <div className="mb-2 flex items-center gap-2 px-2 py-1 text-xs font-semibold text-[#C9D1D9]">
            <FolderTree className="h-4 w-4 text-[#00E676]" />
            <span>NetBridge Repository</span>
          </div>

          <div className="space-y-4">
            {categories.map((cat) => (
              <div key={cat}>
                <div className="px-2 pb-1 text-[11px] font-medium text-[#8B949E]">{cat}</div>
                <div className="space-y-0.5">
                  {NETBRIDGE_FILES.filter((f) => f.category === cat).map((file) => {
                    const active = file.path === selectedFile.path;
                    const shortName = file.path.replace(/^NetBridge\//, '');
                    return (
                      <button
                        key={file.path}
                        type="button"
                        onClick={() => setSelectedPath(file.path)}
                        className={`flex w-full items-center gap-2 rounded-md px-2.5 py-1.5 text-left text-xs font-mono transition-colors ${
                          active
                            ? 'bg-[#161B22] text-[#00E676] border border-[#30363D]'
                            : 'text-[#C9D1D9] hover:bg-[#161B22]/60'
                        }`}
                      >
                        <FileCode2 className="h-3.5 w-3.5 shrink-0 opacity-75" />
                        <span className="truncate">{shortName}</span>
                      </button>
                    );
                  })}
                </div>
              </div>
            ))}
          </div>
        </aside>

        {/* Code Viewer */}
        <div className="flex flex-col lg:col-span-8 xl:col-span-9">
          <div className="flex flex-wrap items-center justify-between gap-3 border-b border-[#30363D] bg-[#161B22] px-4 py-3">
            <div className="min-w-0">
              <div className="truncate font-mono text-xs font-semibold text-[#F0F6FC]">{selectedFile.path}</div>
              <div className="truncate text-xs text-[#8B949E]">{selectedFile.summary}</div>
            </div>
            <button
              type="button"
              onClick={handleCopy}
              className="inline-flex items-center gap-1.5 rounded-md border border-[#30363D] bg-[#0D1117] px-3 py-1.5 text-xs font-medium text-[#E6EDF3] hover:border-[#8B949E] whitespace-nowrap shrink-0"
            >
              {copied ? <Check className="h-3.5 w-3.5 text-[#00E676]" /> : <Copy className="h-3.5 w-3.5" />}
              <span>{copied ? 'Copied' : 'Copy File'}</span>
            </button>
          </div>

          <pre className="max-h-[680px] overflow-auto bg-[#0D1117] p-4 font-mono text-xs leading-relaxed text-[#E6EDF3]">
            <code>{selectedFile.content}</code>
          </pre>
        </div>
      </div>
    </section>
  );
}
