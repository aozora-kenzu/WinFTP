import React, { useState } from 'react';
import {
  ChevronUp,
  ChevronDown,
  ArrowUpRight,
  ArrowDownLeft,
  X,
  RotateCw,
  Trash2,
  Ban,
  Terminal,
  TerminalSquare,
  ArrowLeftRight,
} from 'lucide-react';
import { session, storage, transfer } from '../../wailsjs/go/models';
import { LogEntry } from '../types';
import { formatBytes, formatEta, formatSpeed } from '../utils/format';
import { SSHTerminal } from './SSHTerminal';

interface BottomDrawerProps {
  open: boolean;
  activeTab: 'transfers' | 'logs' | 'terminal';
  height: number;
  jobs: transfer.TransferJob[];
  logs: LogEntry[];
  activeSession?: session.SessionInfo;
  resolvedTheme: 'light' | 'dark';
  vaultStatus: storage.VaultStatus | null;
  compareActive: boolean;
  selectionSummary: string;
  onToggleOpen: () => void;
  onSelectTab: (tab: 'transfers' | 'logs' | 'terminal') => void;
  onResizeHeight: (h: number) => void;
  onCancelJob: (id: string) => void;
  onRetryJob: (id: string) => void;
  onCancelAll: () => void;
  onClearCompleted: () => void;
  onClearLogs: () => void;
}

export const BottomDrawer: React.FC<BottomDrawerProps> = ({
  open,
  activeTab,
  height,
  jobs,
  logs,
  activeSession,
  resolvedTheme,
  vaultStatus,
  compareActive,
  selectionSummary,
  onToggleOpen,
  onSelectTab,
  onResizeHeight,
  onCancelJob,
  onRetryJob,
  onCancelAll,
  onClearCompleted,
  onClearLogs,
}) => {
  const [dragging, setDragging] = useState(false);

  const activeJobs = jobs.filter((j) => j.status === 'active' || j.status === 'queued');
  const totalSpeed = jobs
    .filter((j) => j.status === 'active')
    .reduce((acc, j) => acc + (j.speedBps || 0), 0);

  const startResize = (e: React.MouseEvent) => {
    e.preventDefault();
    setDragging(true);
    const startY = e.clientY;
    const startH = height;

    const onMove = (ev: MouseEvent) => {
      const next = Math.max(120, Math.min(440, startH + (startY - ev.clientY)));
      onResizeHeight(next);
    };
    const onUp = () => {
      setDragging(false);
      window.removeEventListener('mousemove', onMove);
      window.removeEventListener('mouseup', onUp);
    };
    window.addEventListener('mousemove', onMove);
    window.addEventListener('mouseup', onUp);
  };

  const levelColor = (level: string) => {
    switch (level) {
      case 'ERR':
        return 'var(--danger)';
      case 'WARN':
        return 'var(--warning)';
      case 'CMD':
        return 'var(--accent)';
      case 'RESP':
        return 'var(--success)';
      default:
        return 'var(--text-muted)';
    }
  };

  return (
    <div className="shrink-0 flex flex-col">
      {open && (
        <div
          style={{
            height,
            backgroundColor: 'var(--bg-surface)',
            borderColor: 'var(--border-subtle)',
          }}
          className="border-t flex flex-col relative"
        >
          {/* Resize Handle */}
          <div
            onMouseDown={startResize}
            className={`h-1 w-full cursor-row-resize hover:bg-blue-500/40 ${
              dragging ? 'bg-blue-500/50' : ''
            }`}
          />

          {/* Drawer Tab Bar */}
          <div
            className="h-8 px-2.5 border-b flex items-center justify-between shrink-0"
            style={{ backgroundColor: 'var(--bg-subtle)', borderColor: 'var(--border-subtle)' }}
          >
            <div className="flex items-center gap-1">
              <button
                type="button"
                onClick={() => onSelectTab('transfers')}
                className="h-6 px-2.5 rounded text-[11px] font-medium flex items-center gap-1.5 cursor-pointer"
                style={{
                  backgroundColor: activeTab === 'transfers' ? 'var(--bg-surface)' : 'transparent',
                  color: activeTab === 'transfers' ? 'var(--text-primary)' : 'var(--text-secondary)',
                }}
              >
                <ArrowLeftRight size={12} />
                <span>Transfers</span>
                <span
                  className="font-mono-code text-[10px] px-1 rounded"
                  style={{ backgroundColor: 'var(--bg-hover)', color: 'var(--text-muted)' }}
                >
                  {jobs.length}
                </span>
              </button>

              <button
                type="button"
                onClick={() => onSelectTab('logs')}
                className="h-6 px-2.5 rounded text-[11px] font-medium flex items-center gap-1.5 cursor-pointer"
                style={{
                  backgroundColor: activeTab === 'logs' ? 'var(--bg-surface)' : 'transparent',
                  color: activeTab === 'logs' ? 'var(--text-primary)' : 'var(--text-secondary)',
                }}
              >
                <Terminal size={12} />
                <span>Activity Log</span>
                <span
                  className="font-mono-code text-[10px] px-1 rounded"
                  style={{ backgroundColor: 'var(--bg-hover)', color: 'var(--text-muted)' }}
                >
                  {logs.length}
                </span>
              </button>

              {activeSession?.protocol === 'sftp' && (
                <button
                  type="button"
                  onClick={() => onSelectTab('terminal')}
                  className="h-6 px-2.5 rounded text-[11px] font-medium flex items-center gap-1.5 cursor-pointer"
                  style={{
                    backgroundColor: activeTab === 'terminal' ? 'var(--bg-surface)' : 'transparent',
                    color: activeTab === 'terminal' ? 'var(--text-primary)' : 'var(--text-secondary)',
                  }}
                >
                  <TerminalSquare size={12} />
                  <span>SSH Terminal</span>
                  <span
                    className="w-1.5 h-1.5 rounded-full"
                    style={{
                      backgroundColor: activeSession.connected ? 'var(--success)' : 'var(--text-muted)',
                    }}
                  />
                </button>
              )}
            </div>

            <div className="flex items-center gap-1.5">
              {activeTab === 'transfers' ? (
                <>
                  {activeJobs.length > 0 && (
                    <button
                      type="button"
                      onClick={onCancelAll}
                      className="h-6 px-2 rounded text-[11px] flex items-center gap-1 hover:bg-red-500/10 cursor-pointer"
                      style={{ color: 'var(--danger)' }}
                    >
                      <Ban size={11} />
                      <span>Cancel All</span>
                    </button>
                  )}
                  <button
                    type="button"
                    onClick={onClearCompleted}
                    className="h-6 px-2 rounded text-[11px] flex items-center gap-1 hover:bg-black/5 dark:hover:bg-white/10 cursor-pointer"
                    style={{ color: 'var(--text-secondary)' }}
                  >
                    <Trash2 size={11} />
                    <span>Clear Done</span>
                  </button>
                </>
              ) : activeTab === 'logs' ? (
                <button
                  type="button"
                  onClick={onClearLogs}
                  className="h-6 px-2 rounded text-[11px] flex items-center gap-1 hover:bg-black/5 dark:hover:bg-white/10 cursor-pointer"
                  style={{ color: 'var(--text-secondary)' }}
                >
                  <Trash2 size={11} />
                  <span>Clear Log</span>
                </button>
              ) : null}

              <button
                type="button"
                onClick={onToggleOpen}
                title="Collapse Drawer (Ctrl+J)"
                className="h-6 w-6 rounded flex items-center justify-center hover:bg-black/5 dark:hover:bg-white/10"
                style={{ color: 'var(--text-secondary)' }}
              >
                <ChevronDown size={14} />
              </button>
            </div>
          </div>

          {/* Drawer Content */}
          <div className="flex-1 min-h-0 overflow-hidden relative">
            <div className={`h-full overflow-auto ${activeTab === 'terminal' ? 'hidden' : ''}`}>
              {activeTab === 'transfers' ? (
              jobs.length === 0 ? (
                <div className="h-full flex items-center justify-center text-[12px]" style={{ color: 'var(--text-muted)' }}>
                  No queued or recent transfers. Drag files between panes or drop files from Windows Explorer.
                </div>
              ) : (
                <table className="w-full border-collapse text-[11px]">
                  <thead
                    className="sticky top-0 border-b text-left"
                    style={{
                      backgroundColor: 'var(--bg-subtle)',
                      borderColor: 'var(--border-subtle)',
                      color: 'var(--text-muted)',
                    }}
                  >
                    <tr>
                      <th className="py-1 px-2.5">File</th>
                      <th className="py-1 px-2 w-[70px]">Dir</th>
                      <th className="py-1 px-2 w-[180px]">Progress</th>
                      <th className="py-1 px-2 w-[85px] text-right">Speed</th>
                      <th className="py-1 px-2 w-[60px] text-right">ETA</th>
                      <th className="py-1 px-2 w-[90px]">Status</th>
                      <th className="py-1 px-2 w-[56px] text-right">Action</th>
                    </tr>
                  </thead>
                  <tbody>
                    {[...jobs].reverse().map((job) => {
                      const pct =
                        job.totalBytes > 0
                          ? Math.min(100, Math.round((job.transferredBytes / job.totalBytes) * 100))
                          : job.status === 'completed'
                          ? 100
                          : 0;
                      const statusColor =
                        job.status === 'completed'
                          ? 'var(--success)'
                          : job.status === 'failed'
                          ? 'var(--danger)'
                          : job.status === 'active'
                          ? 'var(--accent)'
                          : 'var(--text-muted)';
                      return (
                        <tr key={job.id} className="h-7 border-b" style={{ borderColor: 'var(--border-subtle)' }}>
                          <td className="px-2.5 max-w-0">
                            <div className="truncate font-medium" title={`${job.localPath} ↔ ${job.remotePath}`}>
                              {job.fileName}
                            </div>
                            {job.error && (
                              <div className="truncate text-[10px]" style={{ color: 'var(--danger)' }}>
                                {job.error}
                              </div>
                            )}
                          </td>
                          <td className="px-2 font-mono-code">
                            <span className="inline-flex items-center gap-1">
                              {job.direction === 'upload' ? (
                                <ArrowUpRight size={12} style={{ color: 'var(--accent)' }} />
                              ) : (
                                <ArrowDownLeft size={12} style={{ color: 'var(--success)' }} />
                              )}
                              {job.direction === 'upload' ? 'UP' : 'DOWN'}
                            </span>
                          </td>
                          <td className="px-2">
                            <div className="flex items-center gap-2">
                              <div
                                className="flex-1 h-1.5 rounded-full overflow-hidden"
                                style={{ backgroundColor: 'var(--bg-hover)' }}
                              >
                                <div
                                  className="h-full transition-all"
                                  style={{
                                    width: `${pct}%`,
                                    backgroundColor:
                                      job.status === 'failed'
                                        ? 'var(--danger)'
                                        : job.status === 'completed'
                                        ? 'var(--success)'
                                        : 'var(--accent)',
                                  }}
                                />
                              </div>
                              <span className="font-mono-code tabular-nums w-16 text-right" style={{ color: 'var(--text-secondary)' }}>
                                {formatBytes(job.transferredBytes)}/{formatBytes(job.totalBytes)}
                              </span>
                            </div>
                          </td>
                          <td className="px-2 text-right font-mono-code tabular-nums" style={{ color: 'var(--text-secondary)' }}>
                            {job.status === 'active' ? formatSpeed(job.speedBps) : '—'}
                          </td>
                          <td className="px-2 text-right font-mono-code tabular-nums" style={{ color: 'var(--text-muted)' }}>
                            {job.status === 'active' ? formatEta(job.etaSeconds) : '—'}
                          </td>
                          <td className="px-2 font-mono-code uppercase font-medium" style={{ color: statusColor }}>
                            {job.status}
                          </td>
                          <td className="px-2 text-right">
                            {(job.status === 'active' || job.status === 'queued') && (
                              <button
                                type="button"
                                onClick={() => onCancelJob(job.id)}
                                title="Cancel"
                                className="p-1 rounded hover:bg-red-500/15"
                                style={{ color: 'var(--danger)' }}
                              >
                                <X size={12} />
                              </button>
                            )}
                            {(job.status === 'failed' || job.status === 'cancelled') && (
                              <button
                                type="button"
                                onClick={() => onRetryJob(job.id)}
                                title="Retry"
                                className="p-1 rounded hover:bg-blue-500/15"
                                style={{ color: 'var(--accent)' }}
                              >
                                <RotateCw size={12} />
                              </button>
                            )}
                          </td>
                        </tr>
                      );
                    })}
                  </tbody>
                </table>
              )
            ) : (
              <div className="p-2 font-mono-code text-[11px] space-y-0.5 select-text">
                {logs.length === 0 ? (
                  <div className="py-6 text-center" style={{ color: 'var(--text-muted)' }}>
                    No protocol activity recorded yet.
                  </div>
                ) : (
                  logs.map((l) => (
                    <div key={l.id} className="flex items-start gap-2 leading-5">
                      <span style={{ color: 'var(--text-muted)' }}>{l.timestamp}</span>
                      <span className="w-10 font-semibold shrink-0" style={{ color: levelColor(l.level) }}>
                        [{l.level}]
                      </span>
                      <span className="break-all" style={{ color: 'var(--text-primary)' }}>
                        {l.message}
                      </span>
                    </div>
                  ))
                )}
              </div>
            )}
            </div>

            {activeSession?.protocol === 'sftp' && activeSession.connected && (
              <div className={`h-full w-full ${activeTab === 'terminal' ? 'block' : 'hidden'}`}>
                <SSHTerminal
                  key={activeSession.id}
                  sessionId={activeSession.id}
                  connected={activeSession.connected}
                  visible={open && activeTab === 'terminal'}
                  resolvedTheme={resolvedTheme}
                  initialDir={activeSession.remoteCwd}
                  hostLabel={`${activeSession.username ? `${activeSession.username}@` : ''}${activeSession.host}:${activeSession.port}`}
                  mode="drawer"
                  syncDirPath={activeSession.remoteCwd}
                />
              </div>
            )}
          </div>
        </div>
      )}

      {/* Persistent 26px Status Bar */}
      <footer
        className="h-[26px] px-2.5 border-t flex items-center justify-between text-[11px] shrink-0"
        style={{
          backgroundColor: 'var(--bg-subtle)',
          borderColor: 'var(--border-subtle)',
          color: 'var(--text-secondary)',
        }}
      >
        <div className="flex items-center gap-3 min-w-0">
          <span className="flex items-center gap-1.5 font-medium truncate">
            <span
              className="w-1.5 h-1.5 rounded-full shrink-0"
              style={{ backgroundColor: activeSession?.connected ? 'var(--success)' : 'var(--text-muted)' }}
            />
            {activeSession?.connected
              ? `${activeSession.protocol.toUpperCase()} · ${activeSession.username || 'anonymous'}@${activeSession.host}:${activeSession.port}`
              : 'Disconnected'}
          </span>

          {selectionSummary && (
            <span className="hidden sm:inline font-mono-code" style={{ color: 'var(--text-muted)' }}>
              {selectionSummary}
            </span>
          )}

          {compareActive && (
            <span
              className="px-1.5 py-px rounded font-mono-code text-[10px]"
              style={{ backgroundColor: 'var(--accent-subtle)', color: 'var(--accent)' }}
            >
              Compare ON
            </span>
          )}
        </div>

        <div className="flex items-center gap-3 shrink-0">
          <button
            type="button"
            onClick={onToggleOpen}
            className="flex items-center gap-1.5 hover:underline cursor-pointer"
            style={{ color: activeJobs.length > 0 ? 'var(--accent)' : 'var(--text-secondary)' }}
          >
            <span className="font-mono-code tabular-nums">
              {activeJobs.length > 0
                ? `${activeJobs.length} active · ${formatSpeed(totalSpeed)}`
                : `${jobs.length} transfers`}
            </span>
            {open ? <ChevronDown size={12} /> : <ChevronUp size={12} />}
          </button>

          {vaultStatus && (
            <span className="hidden md:inline font-mono-code text-[10px]" style={{ color: 'var(--text-muted)' }}>
              {vaultStatus.isPortable ? 'Portable' : 'Local'}
            </span>
          )}
        </div>
      </footer>
    </div>
  );
};
