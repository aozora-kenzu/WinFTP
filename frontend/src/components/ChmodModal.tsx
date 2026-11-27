import React, { useState } from 'react';
import { Shield, X } from 'lucide-react';
import { protocol } from '../../wailsjs/go/models';

interface ChmodModalProps {
  entry: protocol.FileEntry;
  onApply: (modeOctal: string, recursive: boolean) => Promise<void>;
  onClose: () => void;
}

function parseModeBits(octal: string): number {
  const clean = octal.replace(/^0+/, '') || '644';
  const parsed = parseInt(clean, 8);
  return Number.isNaN(parsed) ? 0o644 : parsed & 0o777;
}

export const ChmodModal: React.FC<ChmodModalProps> = ({ entry, onApply, onClose }) => {
  const [bits, setBits] = useState<number>(() => parseModeBits(entry.modeOctal || '0644'));
  const [octalText, setOctalText] = useState<string>(() =>
    `0${parseModeBits(entry.modeOctal || '0644').toString(8).padStart(3, '0')}`,
  );
  const [recursive, setRecursive] = useState(false);
  const [saving, setSaving] = useState(false);

  const toggleBit = (mask: number) => {
    const next = bits ^ mask;
    setBits(next);
    setOctalText(`0${next.toString(8).padStart(3, '0')}`);
  };

  const handleOctalChange = (val: string) => {
    setOctalText(val);
    if (/^0?[0-7]{3}$/.test(val)) {
      setBits(parseInt(val, 8) & 0o777);
    }
  };

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    setSaving(true);
    try {
      await onApply(bits.toString(8).padStart(3, '0'), recursive);
      onClose();
    } finally {
      setSaving(false);
    }
  };

  const rows = [
    { label: 'Owner', r: 0o400, w: 0o200, x: 0o100 },
    { label: 'Group', r: 0o040, w: 0o020, x: 0o010 },
    { label: 'Public', r: 0o004, w: 0o002, x: 0o001 },
  ];

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/50 p-4">
      <form
        onSubmit={handleSubmit}
        className="w-full max-w-sm rounded-lg border overflow-hidden"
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
            <Shield size={14} style={{ color: 'var(--accent)' }} />
            Permissions (Chmod)
          </span>
          <button type="button" onClick={onClose} style={{ color: 'var(--text-secondary)' }}>
            <X size={15} />
          </button>
        </div>

        <div className="p-4 space-y-3 text-[12px]">
          <div className="font-mono-code text-[11px] truncate" style={{ color: 'var(--text-secondary)' }}>
            {entry.path}
          </div>

          <table className="w-full text-center border rounded" style={{ borderColor: 'var(--border-subtle)' }}>
            <thead style={{ backgroundColor: 'var(--bg-subtle)', color: 'var(--text-secondary)' }}>
              <tr className="h-7 text-[11px]">
                <th className="text-left px-3">Scope</th>
                <th>Read (4)</th>
                <th>Write (2)</th>
                <th>Exec (1)</th>
              </tr>
            </thead>
            <tbody>
              {rows.map((row) => (
                <tr key={row.label} className="h-8 border-t" style={{ borderColor: 'var(--border-subtle)' }}>
                  <td className="text-left px-3 font-medium">{row.label}</td>
                  <td>
                    <input type="checkbox" checked={(bits & row.r) !== 0} onChange={() => toggleBit(row.r)} />
                  </td>
                  <td>
                    <input type="checkbox" checked={(bits & row.w) !== 0} onChange={() => toggleBit(row.w)} />
                  </td>
                  <td>
                    <input type="checkbox" checked={(bits & row.x) !== 0} onChange={() => toggleBit(row.x)} />
                  </td>
                </tr>
              ))}
            </tbody>
          </table>

          <div className="flex items-center justify-between">
            <span className="font-medium">Octal Value:</span>
            <input
              type="text"
              value={octalText}
              onChange={(e) => handleOctalChange(e.target.value)}
              className="w-24 h-7 px-2 rounded border font-mono-code text-center"
              style={{ backgroundColor: 'var(--bg-canvas)', borderColor: 'var(--border-subtle)' }}
            />
          </div>

          {entry.isDir && (
            <label className="flex items-center gap-2 cursor-pointer">
              <input
                type="checkbox"
                checked={recursive}
                onChange={(e) => setRecursive(e.target.checked)}
              />
              <span>Apply recursively to subdirectories and files</span>
            </label>
          )}
        </div>

        <div
          className="px-4 py-2.5 border-t flex items-center justify-end gap-2"
          style={{ backgroundColor: 'var(--bg-subtle)', borderColor: 'var(--border-subtle)' }}
        >
          <button
            type="button"
            onClick={onClose}
            className="h-7 px-3 rounded border text-[12px]"
            style={{ backgroundColor: 'var(--bg-surface)', borderColor: 'var(--border-subtle)' }}
          >
            Cancel
          </button>
          <button
            type="submit"
            disabled={saving}
            className="h-7 px-4 rounded text-[12px] font-medium text-white cursor-pointer"
            style={{ backgroundColor: 'var(--accent)' }}
          >
            {saving ? 'Applying...' : 'Apply'}
          </button>
        </div>
      </form>
    </div>
  );
};
