import React from 'react';
import { Info, X } from 'lucide-react';
import { protocol } from '../../wailsjs/go/models';
import { formatBytes, formatDate } from '../utils/format';

interface PropertiesModalProps {
  entry: protocol.FileEntry;
  kind: 'local' | 'remote';
  onClose: () => void;
}

export const PropertiesModal: React.FC<PropertiesModalProps> = ({ entry, kind, onClose }) => {
  const rows: [string, string][] = [
    ['Location', kind === 'local' ? 'Local Windows Filesystem' : 'Remote Server'],
    ['Name', entry.name],
    ['Full Path', entry.path],
    ['Type', entry.isDir ? 'Directory' : entry.isSymlink ? 'Symbolic Link' : 'File'],
    ['Size', entry.isDir ? '—' : `${formatBytes(entry.size)} (${entry.size.toLocaleString()} bytes)`],
    ['Modified', formatDate(entry.modTime)],
    ['Permissions', `${entry.permissions} (${entry.modeOctal || '—'})`],
  ];

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/50 p-4" onClick={onClose}>
      <div
        onClick={(e) => e.stopPropagation()}
        className="w-full max-w-md rounded-lg border overflow-hidden"
        style={{
          backgroundColor: 'var(--bg-surface)',
          borderColor: 'var(--border-strong)',
          boxShadow: 'var(--shadow-modal)',
        }}
      >
        <div
          className="h-10 px-4 border-b flex items-center justify-between"
          style={{ backgroundColor: 'var(--bg-subtle)', borderColor: 'var(--border-subtle)' }}
        >
          <span className="text-[13px] font-semibold flex items-center gap-1.5">
            <Info size={14} style={{ color: 'var(--accent)' }} />
            Properties
          </span>
          <button type="button" onClick={onClose} style={{ color: 'var(--text-secondary)' }}>
            <X size={15} />
          </button>
        </div>

        <div className="p-4 space-y-2 text-[12px]">
          {rows.map(([k, v]) => (
            <div key={k} className="grid grid-cols-3 gap-2 py-1 border-b" style={{ borderColor: 'var(--border-subtle)' }}>
              <span className="font-medium" style={{ color: 'var(--text-secondary)' }}>
                {k}
              </span>
              <span className="col-span-2 font-mono-code text-[11px] break-all select-text">{v}</span>
            </div>
          ))}
        </div>

        <div
          className="px-4 py-2.5 border-t flex justify-end"
          style={{ backgroundColor: 'var(--bg-subtle)', borderColor: 'var(--border-subtle)' }}
        >
          <button
            type="button"
            onClick={onClose}
            className="h-7 px-4 rounded text-[12px] font-medium text-white cursor-pointer"
            style={{ backgroundColor: 'var(--accent)' }}
          >
            Close
          </button>
        </div>
      </div>
    </div>
  );
};
