import React, { useState } from 'react';
import { AlertTriangle } from 'lucide-react';
import { ConflictRequest } from '../types';
import { formatBytes, formatDate } from '../utils/format';

interface ConflictModalProps {
  conflict: ConflictRequest;
  onResolve: (action: 'overwrite' | 'overwrite_newer' | 'rename' | 'skip', applyToAll: boolean) => void;
}

export const ConflictModal: React.FC<ConflictModalProps> = ({ conflict, onResolve }) => {
  const [applyToAll, setApplyToAll] = useState(false);

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/50 p-4">
      <div
        className="w-full max-w-md rounded-lg border overflow-hidden"
        style={{
          backgroundColor: 'var(--bg-surface)',
          borderColor: 'var(--border-strong)',
          boxShadow: 'var(--shadow-modal)',
        }}
      >
        <div
          className="h-10 px-4 border-b flex items-center gap-2"
          style={{ backgroundColor: 'var(--bg-subtle)', borderColor: 'var(--border-subtle)' }}
        >
          <AlertTriangle size={15} style={{ color: 'var(--warning)' }} />
          <span className="text-[13px] font-semibold">Destination File Already Exists</span>
        </div>

        <div className="p-4 space-y-3 text-[12px]">
          <div className="font-mono-code text-[12px] font-semibold truncate">{conflict.fileName}</div>

          <div className="grid grid-cols-2 gap-2">
            <div
              className="p-2.5 rounded border space-y-1"
              style={{ backgroundColor: 'var(--bg-canvas)', borderColor: 'var(--border-subtle)' }}
            >
              <div className="text-[10px] font-semibold uppercase" style={{ color: 'var(--text-muted)' }}>
                Source ({conflict.direction === 'upload' ? 'Local' : 'Remote'})
              </div>
              <div className="font-mono-code tabular-nums">{formatBytes(conflict.sourceSize)}</div>
              <div className="font-mono-code text-[11px]" style={{ color: 'var(--text-secondary)' }}>
                {formatDate(conflict.sourceModTime)}
              </div>
            </div>

            <div
              className="p-2.5 rounded border space-y-1"
              style={{ backgroundColor: 'var(--bg-canvas)', borderColor: 'var(--border-subtle)' }}
            >
              <div className="text-[10px] font-semibold uppercase" style={{ color: 'var(--text-muted)' }}>
                Destination ({conflict.direction === 'upload' ? 'Remote' : 'Local'})
              </div>
              <div className="font-mono-code tabular-nums">{formatBytes(conflict.destSize)}</div>
              <div className="font-mono-code text-[11px]" style={{ color: 'var(--text-secondary)' }}>
                {formatDate(conflict.destModTime)}
              </div>
            </div>
          </div>

          <label className="flex items-center gap-2 cursor-pointer pt-1">
            <input
              type="checkbox"
              checked={applyToAll}
              onChange={(e) => setApplyToAll(e.target.checked)}
            />
            <span>Apply this action to all remaining conflicts in this batch</span>
          </label>
        </div>

        <div
          className="px-4 py-2.5 border-t flex flex-wrap items-center justify-end gap-2"
          style={{ backgroundColor: 'var(--bg-subtle)', borderColor: 'var(--border-subtle)' }}
        >
          <button
            type="button"
            onClick={() => onResolve('skip', applyToAll)}
            className="h-7 px-3 rounded border text-[12px] cursor-pointer"
            style={{ backgroundColor: 'var(--bg-surface)', borderColor: 'var(--border-subtle)' }}
          >
            Skip
          </button>
          <button
            type="button"
            onClick={() => onResolve('rename', applyToAll)}
            className="h-7 px-3 rounded border text-[12px] cursor-pointer"
            style={{ backgroundColor: 'var(--bg-surface)', borderColor: 'var(--border-subtle)' }}
          >
            Rename
          </button>
          <button
            type="button"
            onClick={() => onResolve('overwrite_newer', applyToAll)}
            className="h-7 px-3 rounded border text-[12px] cursor-pointer"
            style={{ backgroundColor: 'var(--bg-surface)', borderColor: 'var(--border-subtle)' }}
          >
            Overwrite if Newer
          </button>
          <button
            type="button"
            onClick={() => onResolve('overwrite', applyToAll)}
            className="h-7 px-3 rounded text-[12px] font-medium text-white cursor-pointer"
            style={{ backgroundColor: 'var(--accent)' }}
          >
            Overwrite
          </button>
        </div>
      </div>
    </div>
  );
};
