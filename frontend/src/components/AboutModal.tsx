import React from 'react';
import { X, RefreshCw, Download, ExternalLink, Send, Loader2 } from 'lucide-react';
import { updater } from '../../wailsjs/go/models';
import { UpdateProgressEvent } from '../types';
import { formatBytes } from '../utils/format';

interface AboutModalProps {
  appInfo: updater.AppInfo | null;
  updateResult: updater.UpdateCheckResult | null;
  updateProgress: UpdateProgressEvent | null;
  checkingUpdate: boolean;
  applyingUpdate: boolean;
  onCheckUpdate: () => void;
  onApplyUpdate: () => void;
  onOpenURL: (url: string) => void;
  onClose: () => void;
}

export const AboutModal: React.FC<AboutModalProps> = ({
  appInfo,
  updateResult,
  updateProgress,
  checkingUpdate,
  applyingUpdate,
  onCheckUpdate,
  onApplyUpdate,
  onOpenURL,
  onClose,
}) => {
  const version = appInfo?.version || 'v1.0.0';
  const hasUpdate = !!updateResult?.updateAvailable;

  const statusLine = (() => {
    if (applyingUpdate && updateProgress) {
      return `${updateProgress.message}${updateProgress.totalBytes > 0 ? ` (${updateProgress.percent}%)` : ''}`;
    }
    if (checkingUpdate) return 'Checking GitHub releases...';
    if (updateResult) {
      const checkedSuffix = updateResult.checkedAt ? ` · Last checked: ${updateResult.checkedAt}` : '';
      return `${updateResult.message}${checkedSuffix}`;
    }
    return `WinFTP ${version} · Ready to check GitHub releases`;
  })();

  const metadataRows: { label: string; value: string; link?: string; mono?: boolean }[] = [
    { label: 'Version', value: version, mono: true },
    { label: 'Developer', value: appInfo?.developer || 'AKZ Team' },
    {
      label: 'Email',
      value: appInfo?.email || 'aozora@botsec.dev',
      link: `mailto:${appInfo?.email || 'aozora@botsec.dev'}`,
      mono: true,
    },
    {
      label: 'Website',
      value: appInfo?.website || 'https://botsec.dev',
      link: appInfo?.website || 'https://botsec.dev',
      mono: true,
    },
    {
      label: 'Telegram',
      value: appInfo?.telegram || 'https://t.me/AozoraKZ',
      link: appInfo?.telegram || 'https://t.me/AozoraKZ',
      mono: true,
    },
    {
      label: 'GitHub Repo',
      value: appInfo?.githubRepo || 'https://github.com/aozora-kenzu/WinFTP',
      link: appInfo?.githubRepo || 'https://github.com/aozora-kenzu/WinFTP',
      mono: true,
    },
    { label: 'License', value: appInfo?.license || 'MIT License (Copyright © 2026 AKZ Team)' },
    { label: 'Built With', value: appInfo?.builtWith || 'Go + Wails v2 + React + TypeScript' },
    { label: 'App Folder', value: appInfo?.appFolder || '—', mono: true },
    { label: 'Data Folder', value: appInfo?.dataFolder || '—', mono: true },
  ];

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/55 p-4" onClick={onClose}>
      <div
        onClick={(e) => e.stopPropagation()}
        className="w-full max-w-[600px] rounded-lg border overflow-hidden flex flex-col max-h-[88vh]"
        style={{
          backgroundColor: 'var(--bg-surface)',
          borderColor: 'var(--border-strong)',
          boxShadow: 'var(--shadow-modal)',
        }}
      >
        {/* Header */}
        <div
          className="h-11 px-4 border-b flex items-center justify-between shrink-0"
          style={{ backgroundColor: 'var(--bg-subtle)', borderColor: 'var(--border-subtle)' }}
        >
          <span className="text-[14px] font-semibold">About WinFTP</span>
          <button
            type="button"
            onClick={onClose}
            className="h-7 w-7 rounded border flex items-center justify-center hover:bg-black/5 dark:hover:bg-white/10 cursor-pointer"
            style={{ borderColor: 'var(--border-subtle)', color: 'var(--text-secondary)' }}
          >
            <X size={14} />
          </button>
        </div>

        {/* Body */}
        <div className="flex-1 overflow-y-auto p-4 space-y-3 text-[12px]">
          {/* Hero */}
          <div className="flex items-center gap-3.5">
            <div
              className="w-11 h-11 rounded-xl flex items-center justify-center shrink-0"
              style={{ backgroundColor: 'var(--accent)' }}
            >
              <svg width="24" height="24" viewBox="0 0 24 24" fill="none" aria-hidden="true">
                <path
                  d="M5 9H18M14 5L18 9L14 13"
                  stroke="#FFFFFF"
                  strokeWidth="2.1"
                  strokeLinecap="round"
                  strokeLinejoin="round"
                />
                <path
                  d="M19 15H6M10 11L6 15L10 19"
                  stroke="#C8DCFF"
                  strokeWidth="2.1"
                  strokeLinecap="round"
                  strokeLinejoin="round"
                />
              </svg>
            </div>
            <div className="min-w-0">
              <div className="flex items-center gap-2">
                <span className="text-[16px] font-semibold tracking-tight">WinFTP</span>
                <span
                  className="font-mono-code text-[11px] px-2 py-0.5 rounded font-medium border"
                  style={{
                    backgroundColor: 'var(--success-subtle)',
                    borderColor: 'var(--success)',
                    color: 'var(--success)',
                  }}
                >
                  {version}
                </span>
              </div>
              <div className="text-[12px]" style={{ color: 'var(--text-secondary)' }}>
                Portable Modern FTP, FTPS, SFTP &amp; SSH Client
              </div>
            </div>
          </div>

          {/* Application Update Card */}
          <div
            className="p-3 rounded-md border space-y-2.5"
            style={{
              backgroundColor: 'var(--bg-canvas)',
              borderColor: hasUpdate ? 'var(--accent)' : 'var(--border-subtle)',
            }}
          >
            <div className="flex items-center justify-between gap-3">
              <div className="min-w-0">
                <div className="text-[13px] font-semibold">Application Update</div>
                <div
                  className="font-mono-code text-[11px] truncate"
                  style={{
                    color:
                      updateResult?.status === 'error'
                        ? 'var(--danger)'
                        : hasUpdate
                        ? 'var(--accent)'
                        : 'var(--text-secondary)',
                  }}
                  title={statusLine}
                >
                  {statusLine}
                </div>
              </div>

              <div className="flex items-center gap-1.5 shrink-0">
                <button
                  type="button"
                  disabled={checkingUpdate || applyingUpdate}
                  onClick={onCheckUpdate}
                  className="h-8 px-3 rounded border text-[12px] font-medium flex items-center gap-1.5 cursor-pointer disabled:opacity-50"
                  style={{
                    backgroundColor: 'var(--bg-surface)',
                    borderColor: 'var(--border-strong)',
                    color: 'var(--text-primary)',
                  }}
                >
                  <RefreshCw size={12} className={checkingUpdate ? 'animate-spin' : ''} />
                  <span>{checkingUpdate ? 'Checking...' : 'Check App Update'}</span>
                </button>

                {hasUpdate && updateResult?.assetUrl && (
                  <button
                    type="button"
                    disabled={applyingUpdate}
                    onClick={onApplyUpdate}
                    className="h-8 px-3 rounded text-[12px] font-medium text-white flex items-center gap-1.5 cursor-pointer disabled:opacity-60"
                    style={{ backgroundColor: 'var(--accent)' }}
                  >
                    {applyingUpdate ? (
                      <Loader2 size={12} className="animate-spin" />
                    ) : (
                      <Download size={12} />
                    )}
                    <span>{applyingUpdate ? 'Updating...' : 'Update & Restart'}</span>
                  </button>
                )}

                {hasUpdate && !updateResult?.assetUrl && updateResult?.releaseUrl && (
                  <button
                    type="button"
                    onClick={() => onOpenURL(updateResult.releaseUrl)}
                    className="h-8 px-3 rounded text-[12px] font-medium text-white flex items-center gap-1.5 cursor-pointer"
                    style={{ backgroundColor: 'var(--accent)' }}
                  >
                    <ExternalLink size={12} />
                    <span>Open Release</span>
                  </button>
                )}
              </div>
            </div>

            {applyingUpdate && updateProgress && (
              <div className="space-y-1">
                <div className="h-1.5 w-full rounded-full overflow-hidden" style={{ backgroundColor: 'var(--bg-hover)' }}>
                  <div
                    className="h-full transition-all"
                    style={{ width: `${updateProgress.percent || 10}%`, backgroundColor: 'var(--accent)' }}
                  />
                </div>
                {updateProgress.totalBytes > 0 && (
                  <div className="font-mono-code text-[10px] text-right" style={{ color: 'var(--text-muted)' }}>
                    {formatBytes(updateProgress.downloadedBytes)} / {formatBytes(updateProgress.totalBytes)}
                  </div>
                )}
              </div>
            )}

            {hasUpdate && updateResult?.releaseNotes && !applyingUpdate && (
              <div
                className="p-2 rounded border text-[11px] font-mono-code max-h-24 overflow-y-auto whitespace-pre-wrap"
                style={{
                  backgroundColor: 'var(--bg-surface)',
                  borderColor: 'var(--border-subtle)',
                  color: 'var(--text-secondary)',
                }}
              >
                {updateResult.releaseNotes}
              </div>
            )}
          </div>

          {/* Description Card */}
          <div
            className="p-3 rounded-md border leading-relaxed"
            style={{
              backgroundColor: 'var(--bg-canvas)',
              borderColor: 'var(--border-subtle)',
              color: 'var(--text-secondary)',
            }}
          >
            Portable Windows desktop client for FTP, FTPS, SFTP, and interactive SSH terminal management with
            encrypted portable credential storage (AES-256-GCM), dual-pane file transfers, directory compare,
            and built-in remote file editing.
          </div>

          {/* Metadata Table */}
          <div
            className="p-3 rounded-md border space-y-2"
            style={{ backgroundColor: 'var(--bg-canvas)', borderColor: 'var(--border-subtle)' }}
          >
            {metadataRows.map((row) => (
              <div key={row.label} className="grid grid-cols-12 gap-2 items-start">
                <span className="col-span-3 font-medium" style={{ color: 'var(--text-muted)' }}>
                  {row.label}
                </span>
                <div className="col-span-9 min-w-0">
                  {row.link ? (
                    <button
                      type="button"
                      onClick={() => onOpenURL(row.link!)}
                      className={`text-left hover:underline break-all cursor-pointer ${
                        row.mono ? 'font-mono-code text-[11px]' : ''
                      }`}
                      style={{ color: 'var(--accent)' }}
                    >
                      {row.value}
                    </button>
                  ) : (
                    <span
                      className={`break-all select-text ${row.mono ? 'font-mono-code text-[11px]' : ''}`}
                      style={{
                        color:
                          row.label === 'Version' || row.label === 'App Folder' || row.label === 'Data Folder'
                            ? 'var(--accent)'
                            : 'var(--text-primary)',
                      }}
                    >
                      {row.value}
                    </span>
                  )}
                </div>
              </div>
            ))}
          </div>
        </div>

        {/* Footer */}
        <div
          className="px-4 py-2.5 border-t flex items-center justify-between shrink-0"
          style={{ backgroundColor: 'var(--bg-subtle)', borderColor: 'var(--border-subtle)' }}
        >
          <div className="flex items-center gap-2">
            <button
              type="button"
              onClick={() => onOpenURL(appInfo?.githubRepo || 'https://github.com/aozora-kenzu/WinFTP')}
              className="h-7 px-3 rounded border text-[12px] font-medium flex items-center gap-1.5 cursor-pointer"
              style={{
                backgroundColor: 'var(--bg-surface)',
                borderColor: 'var(--border-subtle)',
                color: 'var(--text-primary)',
              }}
            >
              <ExternalLink size={12} />
              <span>Open GitHub</span>
            </button>
            <button
              type="button"
              onClick={() => onOpenURL(appInfo?.telegram || 'https://t.me/AozoraKZ')}
              className="h-7 px-3 rounded border text-[12px] font-medium flex items-center gap-1.5 cursor-pointer"
              style={{
                backgroundColor: 'var(--bg-surface)',
                borderColor: 'var(--border-subtle)',
                color: 'var(--text-primary)',
              }}
            >
              <Send size={12} />
              <span>Contact Telegram</span>
            </button>
          </div>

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
