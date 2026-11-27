import React, { useState, useMemo, useRef, useEffect } from 'react';
import {
  Folder,
  FileText,
  FileCode2,
  FileArchive,
  FileImage,
  ArrowUp,
  RefreshCw,
  FolderPlus,
  FilePlus2,
  Search,
  Upload,
  Download,
  Pencil,
  Trash2,
  Shield,
  Info,
  Copy,
  FolderOpen,
  ArrowUpDown,
  Server,
  HardDrive,
} from 'lucide-react';
import { localfs, protocol } from '../../wailsjs/go/models';
import { CompareStatus, SortDirection, SortField } from '../types';
import {
  formatBytes,
  formatDate,
  isTextEditable,
  splitBreadcrumbsPosix,
  splitBreadcrumbsWin,
} from '../utils/format';

export interface InternalDragPayload {
  sourceKind: 'local' | 'remote';
  paths: string[];
}

interface FilePaneProps {
  kind: 'local' | 'remote';
  title: string;
  cwd: string;
  entries: protocol.FileEntry[];
  loading: boolean;
  connected?: boolean;
  drives?: localfs.DriveInfo[];
  selectedPaths: string[];
  compareActive: boolean;
  compareMap?: Map<string, CompareStatus>;
  isActivePane: boolean;
  internalDrag: InternalDragPayload | null;
  onInternalDragStart: (payload: InternalDragPayload) => void;
  onInternalDragEnd: () => void;
  onFocusPane: () => void;
  onSelectPaths: (paths: string[]) => void;
  onNavigate: (targetPath: string) => void;
  onUp: () => void;
  onRefresh: () => void;
  onSelectDrive?: (drivePath: string) => void;
  onCreateFolder: (name: string) => Promise<void>;
  onCreateFile: (name: string) => Promise<void>;
  onRename: (entry: protocol.FileEntry, newName: string) => Promise<void>;
  onDelete: (entries: protocol.FileEntry[]) => Promise<void>;
  onTransferPrimary: (entries: protocol.FileEntry[]) => void;
  onEditFile: (entry: protocol.FileEntry) => void;
  onChmod?: (entry: protocol.FileEntry) => void;
  onProperties: (entry: protocol.FileEntry) => void;
  onRevealLocal?: (entry: protocol.FileEntry) => void;
  onDropFromOtherPane: (sourceKind: 'local' | 'remote', paths: string[]) => void;
  onPickFilesUpload?: () => void;
  onCopyPath: (path: string) => void;
}

const CODE_EXTS = new Set([
  'js', 'jsx', 'ts', 'tsx', 'go', 'rs', 'py', 'php', 'json', 'html', 'css', 'scss',
  'yaml', 'yml', 'toml', 'xml', 'sql', 'sh', 'ps1', 'md', 'env', 'conf', 'ini',
]);
const ARCHIVE_EXTS = new Set(['zip', 'tar', 'gz', 'bz2', 'xz', '7z', 'rar']);
const IMAGE_EXTS = new Set(['png', 'jpg', 'jpeg', 'gif', 'webp', 'svg', 'ico', 'bmp']);

function renderFileIcon(entry: protocol.FileEntry) {
  if (entry.isDir) {
    return <Folder size={14} className="shrink-0" style={{ color: 'var(--accent)' }} />;
  }
  const ext = (entry.extension || '').toLowerCase();
  if (CODE_EXTS.has(ext)) {
    return <FileCode2 size={14} className="shrink-0" style={{ color: 'var(--text-secondary)' }} />;
  }
  if (ARCHIVE_EXTS.has(ext)) {
    return <FileArchive size={14} className="shrink-0" style={{ color: 'var(--warning)' }} />;
  }
  if (IMAGE_EXTS.has(ext)) {
    return <FileImage size={14} className="shrink-0" style={{ color: 'var(--success)' }} />;
  }
  return <FileText size={14} className="shrink-0" style={{ color: 'var(--text-muted)' }} />;
}

function compareBadge(status?: CompareStatus) {
  if (!status || status === 'same') return null;
  const map: Record<Exclude<CompareStatus, 'same'>, { label: string; color: string; bg: string }> = {
    only_local: { label: 'LOCAL', color: 'var(--accent)', bg: 'var(--accent-subtle)' },
    only_remote: { label: 'REMOTE', color: 'var(--accent)', bg: 'var(--accent-subtle)' },
    newer: { label: 'NEWER', color: 'var(--success)', bg: 'var(--success-subtle)' },
    older: { label: 'OLDER', color: 'var(--warning)', bg: 'var(--warning-subtle)' },
    size_diff: { label: 'DIFF', color: 'var(--danger)', bg: 'var(--danger-subtle)' },
  };
  const cfg = map[status];
  return (
    <span
      className="font-mono-code text-[9px] px-1 py-px rounded font-medium shrink-0"
      style={{ color: cfg.color, backgroundColor: cfg.bg }}
    >
      {cfg.label}
    </span>
  );
}

export const FilePane: React.FC<FilePaneProps> = ({
  kind,
  title,
  cwd,
  entries,
  loading,
  connected = true,
  drives = [],
  selectedPaths,
  compareActive,
  compareMap,
  isActivePane,
  internalDrag,
  onInternalDragStart,
  onInternalDragEnd,
  onFocusPane,
  onSelectPaths,
  onNavigate,
  onUp,
  onRefresh,
  onSelectDrive,
  onCreateFolder,
  onCreateFile,
  onRename,
  onDelete,
  onTransferPrimary,
  onEditFile,
  onChmod,
  onProperties,
  onRevealLocal,
  onDropFromOtherPane,
  onPickFilesUpload,
  onCopyPath,
}) => {
  const [filterText, setFilterText] = useState('');
  const [editingPath, setEditingPath] = useState(false);
  const [pathDraft, setPathDraft] = useState(cwd);
  const [sortField, setSortField] = useState<SortField>('name');
  const [sortDir, setSortDir] = useState<SortDirection>('asc');
  const [anchorIndex, setAnchorIndex] = useState<number>(-1);
  const [dragOver, setDragOver] = useState(false);

  const [inlinePrompt, setInlinePrompt] = useState<{
    mode: 'mkdir' | 'newfile' | 'rename';
    target?: protocol.FileEntry;
    value: string;
  } | null>(null);

  const [ctxMenu, setCtxMenu] = useState<{
    x: number;
    y: number;
    entry: protocol.FileEntry | null;
  } | null>(null);

  const containerRef = useRef<HTMLDivElement>(null);

  useEffect(() => {
    setPathDraft(cwd);
  }, [cwd]);

  useEffect(() => {
    const closeMenu = () => setCtxMenu(null);
    window.addEventListener('click', closeMenu);
    return () => window.removeEventListener('click', closeMenu);
  }, []);

  const sortedEntries = useMemo(() => {
    const q = filterText.trim().toLowerCase();
    const filtered = q ? entries.filter((e) => e.name.toLowerCase().includes(q)) : [...entries];

    filtered.sort((a, b) => {
      if (a.isDir !== b.isDir) return a.isDir ? -1 : 1;
      let cmp = 0;
      switch (sortField) {
        case 'size':
          cmp = a.size - b.size;
          break;
        case 'modTime':
          cmp = a.modTimeMs - b.modTimeMs;
          break;
        case 'permissions':
          cmp = a.permissions.localeCompare(b.permissions);
          break;
        default:
          cmp = a.name.localeCompare(b.name, undefined, { sensitivity: 'base' });
      }
      return sortDir === 'asc' ? cmp : -cmp;
    });
    return filtered;
  }, [entries, filterText, sortField, sortDir]);

  const selectedSet = useMemo(() => new Set(selectedPaths), [selectedPaths]);
  const selectedEntries = useMemo(
    () => sortedEntries.filter((e) => selectedSet.has(e.path)),
    [sortedEntries, selectedSet],
  );

  const breadcrumbs = useMemo(
    () => (kind === 'remote' ? splitBreadcrumbsPosix(cwd) : splitBreadcrumbsWin(cwd)),
    [kind, cwd],
  );

  const toggleSort = (field: SortField) => {
    if (sortField === field) {
      setSortDir((d) => (d === 'asc' ? 'desc' : 'asc'));
    } else {
      setSortField(field);
      setSortDir('asc');
    }
  };

  const handleRowClick = (e: React.MouseEvent, entry: protocol.FileEntry, index: number) => {
    onFocusPane();
    if (e.shiftKey && anchorIndex >= 0 && anchorIndex < sortedEntries.length) {
      const start = Math.min(anchorIndex, index);
      const end = Math.max(anchorIndex, index);
      const range = sortedEntries.slice(start, end + 1).map((x) => x.path);
      onSelectPaths(range);
      return;
    }
    if (e.ctrlKey || e.metaKey) {
      if (selectedSet.has(entry.path)) {
        onSelectPaths(selectedPaths.filter((p) => p !== entry.path));
      } else {
        onSelectPaths([...selectedPaths, entry.path]);
      }
      setAnchorIndex(index);
      return;
    }
    onSelectPaths([entry.path]);
    setAnchorIndex(index);
  };

  const handleRowDoubleClick = (entry: protocol.FileEntry) => {
    if (entry.isDir) {
      onNavigate(entry.path);
    } else if (isTextEditable(entry.name, entry.size)) {
      onEditFile(entry);
    } else {
      onTransferPrimary([entry]);
    }
  };

  const handleKeyDown = (e: React.KeyboardEvent) => {
    if (inlinePrompt || editingPath) return;
    if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'a') {
      e.preventDefault();
      onSelectPaths(sortedEntries.map((x) => x.path));
      return;
    }
    if (e.key === 'Backspace') {
      e.preventDefault();
      onUp();
      return;
    }
    if (e.key === 'F5') {
      e.preventDefault();
      onRefresh();
      return;
    }
    if (e.key === 'Delete' && selectedEntries.length > 0) {
      e.preventDefault();
      onDelete(selectedEntries);
      return;
    }
    if (e.key === 'F2' && selectedEntries.length === 1) {
      e.preventDefault();
      setInlinePrompt({ mode: 'rename', target: selectedEntries[0], value: selectedEntries[0].name });
      return;
    }
    if (e.key === 'Enter' && selectedEntries.length === 1) {
      e.preventDefault();
      handleRowDoubleClick(selectedEntries[0]);
      return;
    }
    if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
      e.preventDefault();
      if (sortedEntries.length === 0) return;
      const cur = anchorIndex >= 0 ? anchorIndex : 0;
      const next =
        e.key === 'ArrowDown'
          ? Math.min(sortedEntries.length - 1, cur + (selectedPaths.length ? 1 : 0))
          : Math.max(0, cur - 1);
      setAnchorIndex(next);
      onSelectPaths([sortedEntries[next].path]);
    }
  };

  const submitInlinePrompt = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!inlinePrompt) return;
    const trimmed = inlinePrompt.value.trim();
    if (!trimmed) return;
    const p = inlinePrompt;
    setInlinePrompt(null);
    if (p.mode === 'mkdir') {
      await onCreateFolder(trimmed);
    } else if (p.mode === 'newfile') {
      await onCreateFile(trimmed);
    } else if (p.mode === 'rename' && p.target) {
      await onRename(p.target, trimmed);
    }
  };

  const openContextMenu = (e: React.MouseEvent, entry: protocol.FileEntry | null) => {
    e.preventDefault();
    onFocusPane();
    if (entry && !selectedSet.has(entry.path)) {
      onSelectPaths([entry.path]);
    }
    const x = Math.min(e.clientX, window.innerWidth - 210);
    const y = Math.min(e.clientY, window.innerHeight - 290);
    setCtxMenu({ x, y, entry });
  };

  const handleDragStart = (e: React.DragEvent, entry: protocol.FileEntry) => {
    const pathsToDrag = selectedSet.has(entry.path) ? selectedPaths : [entry.path];
    const payload: InternalDragPayload = { sourceKind: kind, paths: pathsToDrag };
    onInternalDragStart(payload);
    e.dataTransfer.setData('application/x-winftp-drag', JSON.stringify(payload));
    e.dataTransfer.setData('text/plain', pathsToDrag.join('\n'));
    e.dataTransfer.effectAllowed = 'copy';
  };

  const handleDragEnd = () => {
    setDragOver(false);
    onInternalDragEnd();
  };

  const canAcceptInternalDrag = !!(internalDrag && internalDrag.sourceKind !== kind && connected);

  const handleDragOver = (e: React.DragEvent) => {
    if (canAcceptInternalDrag || e.dataTransfer.types.includes('application/x-winftp-drag')) {
      if (!connected) return;
      e.preventDefault();
      e.dataTransfer.dropEffect = 'copy';
      if (!dragOver) setDragOver(true);
    }
  };

  const handleDragLeave = (e: React.DragEvent) => {
    if (e.currentTarget.contains(e.relatedTarget as Node)) return;
    setDragOver(false);
  };

  const handleDrop = (e: React.DragEvent) => {
    setDragOver(false);
    if (internalDrag && internalDrag.sourceKind !== kind) {
      e.preventDefault();
      e.stopPropagation();
      const { sourceKind, paths } = internalDrag;
      onInternalDragEnd();
      if (connected && paths.length > 0) {
        onDropFromOtherPane(sourceKind, paths);
      }
      return;
    }

    const raw = e.dataTransfer.getData('application/x-winftp-drag');
    if (!raw) return;
    e.preventDefault();
    e.stopPropagation();
    try {
      const parsed = JSON.parse(raw) as InternalDragPayload;
      if (parsed.sourceKind !== kind && Array.isArray(parsed.paths) && parsed.paths.length > 0 && connected) {
        onDropFromOtherPane(parsed.sourceKind, parsed.paths);
      }
    } catch {
      // ignore invalid drag payload
    }
  };

  const currentDrive = useMemo(() => {
    if (kind !== 'local') return '';
    const m = cwd.match(/^[A-Za-z]:\\/);
    return m ? m[0].toUpperCase() : drives[0]?.path || 'C:\\';
  }, [kind, cwd, drives]);

  const dropAttr =
    kind === 'remote' && connected
      ? ({ '--wails-drop-target': 'drop' } as React.CSSProperties)
      : undefined;

  return (
    <section
      ref={containerRef}
      tabIndex={0}
      onMouseDown={onFocusPane}
      onClick={onFocusPane}
      onKeyDown={handleKeyDown}
      onDragOver={handleDragOver}
      onDragLeave={handleDragLeave}
      onDrop={handleDrop}
      style={{
        backgroundColor: 'var(--bg-surface)',
        boxShadow: isActivePane ? 'inset 0 0 0 2px var(--accent)' : 'none',
        ...dropAttr,
      }}
      className={`flex-1 min-w-0 h-full flex flex-col outline-none relative wails-drop-zone ${
        dragOver ? 'drop-active' : ''
      }`}
    >
      {/* Pane Top Header */}
      <div
        className="h-9 px-2.5 flex items-center justify-between gap-2 border-b shrink-0"
        style={{
          backgroundColor: 'var(--bg-subtle)',
          borderColor: 'var(--border-subtle)',
        }}
      >
        <div className="flex items-center gap-2 min-w-0">
          {kind === 'local' ? (
            <HardDrive size={13} style={{ color: isActivePane ? 'var(--accent)' : 'var(--text-secondary)' }} />
          ) : (
            <Server size={13} style={{ color: connected && isActivePane ? 'var(--accent)' : 'var(--text-muted)' }} />
          )}
          <span
            className="text-[11px] font-semibold uppercase tracking-wider shrink-0"
            style={{ color: isActivePane ? 'var(--text-primary)' : 'var(--text-secondary)' }}
          >
            {title}
          </span>

          {kind === 'local' && drives.length > 0 && onSelectDrive && (
            <select
              value={currentDrive}
              onChange={(e) => onSelectDrive(e.target.value)}
              className="h-5 px-1 rounded border font-mono-code text-[11px]"
              style={{
                backgroundColor: 'var(--bg-surface)',
                borderColor: 'var(--border-subtle)',
                color: 'var(--text-primary)',
              }}
            >
              {drives.map((d) => (
                <option key={d.path} value={d.path.toUpperCase()}>
                  {d.name}
                </option>
              ))}
            </select>
          )}
        </div>

        {/* Action Toolbar */}
        <div className="flex items-center gap-1 shrink-0">
          <div className="relative">
            <Search size={11} className="absolute left-1.5 top-1/2 -translate-y-1/2" style={{ color: 'var(--text-muted)' }} />
            <input
              type="text"
              value={filterText}
              onChange={(e) => setFilterText(e.target.value)}
              placeholder="Filter..."
              className="h-6 w-[105px] pl-5 pr-1.5 rounded border text-[11px]"
              style={{
                backgroundColor: 'var(--bg-surface)',
                borderColor: 'var(--border-subtle)',
                color: 'var(--text-primary)',
              }}
            />
          </div>

          <button
            type="button"
            onClick={onUp}
            disabled={!connected}
            title="Parent Folder (Backspace)"
            className="h-6 w-6 rounded flex items-center justify-center hover:bg-black/5 dark:hover:bg-white/10 disabled:opacity-40"
            style={{ color: 'var(--text-secondary)' }}
          >
            <ArrowUp size={13} />
          </button>
          <button
            type="button"
            onClick={onRefresh}
            disabled={!connected}
            title="Refresh (F5)"
            className="h-6 w-6 rounded flex items-center justify-center hover:bg-black/5 dark:hover:bg-white/10 disabled:opacity-40"
            style={{ color: 'var(--text-secondary)' }}
          >
            <RefreshCw size={12} className={loading ? 'animate-spin' : ''} />
          </button>
          <button
            type="button"
            onClick={() => setInlinePrompt({ mode: 'mkdir', value: '' })}
            disabled={!connected}
            title="New Folder"
            className="h-6 w-6 rounded flex items-center justify-center hover:bg-black/5 dark:hover:bg-white/10 disabled:opacity-40"
            style={{ color: 'var(--text-secondary)' }}
          >
            <FolderPlus size={13} />
          </button>
          <button
            type="button"
            onClick={() => setInlinePrompt({ mode: 'newfile', value: '' })}
            disabled={!connected}
            title="New File"
            className="h-6 w-6 rounded flex items-center justify-center hover:bg-black/5 dark:hover:bg-white/10 disabled:opacity-40"
            style={{ color: 'var(--text-secondary)' }}
          >
            <FilePlus2 size={13} />
          </button>
          {kind === 'remote' && onPickFilesUpload && (
            <button
              type="button"
              onClick={onPickFilesUpload}
              disabled={!connected}
              title="Upload Files from PC..."
              className="h-6 px-2 rounded text-[11px] font-medium flex items-center gap-1 disabled:opacity-40 cursor-pointer"
              style={{
                backgroundColor: 'var(--accent-subtle)',
                color: 'var(--accent)',
              }}
            >
              <Upload size={11} />
              <span>Upload</span>
            </button>
          )}
        </div>
      </div>

      {/* Breadcrumb / Path Input */}
      <div
        className="h-7 px-2.5 flex items-center border-b shrink-0 overflow-hidden"
        style={{
          backgroundColor: 'var(--bg-canvas)',
          borderColor: 'var(--border-subtle)',
        }}
        onClick={() => {
          if (connected && !editingPath) {
            setPathDraft(cwd);
            setEditingPath(true);
          }
        }}
      >
        {editingPath ? (
          <form
            className="w-full"
            onSubmit={(e) => {
              e.preventDefault();
              setEditingPath(false);
              if (pathDraft.trim()) onNavigate(pathDraft.trim());
            }}
          >
            <input
              autoFocus
              type="text"
              value={pathDraft}
              onChange={(e) => setPathDraft(e.target.value)}
              onBlur={() => setEditingPath(false)}
              onKeyDown={(e) => {
                if (e.key === 'Escape') setEditingPath(false);
              }}
              className="w-full h-5 px-1.5 rounded border font-mono-code text-[11px]"
              style={{
                backgroundColor: 'var(--bg-surface)',
                borderColor: 'var(--accent)',
                color: 'var(--text-primary)',
              }}
            />
          </form>
        ) : (
          <div className="flex items-center gap-1 overflow-x-auto text-[11px] font-mono-code whitespace-nowrap w-full">
            {breadcrumbs.map((b, idx) => {
              const showSep = kind === 'remote' ? idx > 1 : idx > 0;
              const sepChar = kind === 'remote' ? '/' : '\\';
              return (
                <React.Fragment key={b.path}>
                  {showSep && <span style={{ color: 'var(--text-muted)' }}>{sepChar}</span>}
                  <button
                    type="button"
                    onClick={(e) => {
                      e.stopPropagation();
                      if (connected) onNavigate(b.path);
                    }}
                    className="px-1 rounded hover:bg-black/5 dark:hover:bg-white/10"
                    style={{
                      color: idx === breadcrumbs.length - 1 ? 'var(--text-primary)' : 'var(--text-secondary)',
                    }}
                  >
                    {b.label}
                  </button>
                </React.Fragment>
              );
            })}
          </div>
        )}
      </div>

      {/* Inline Create/Rename Bar */}
      {inlinePrompt && (
        <form
          onSubmit={submitInlinePrompt}
          className="px-2.5 py-1.5 border-b flex items-center gap-2 shrink-0"
          style={{ backgroundColor: 'var(--accent-subtle)', borderColor: 'var(--border-subtle)' }}
        >
          <span className="text-[11px] font-medium" style={{ color: 'var(--accent)' }}>
            {inlinePrompt.mode === 'mkdir'
              ? 'New folder:'
              : inlinePrompt.mode === 'newfile'
              ? 'New file:'
              : 'Rename:'}
          </span>
          <input
            autoFocus
            type="text"
            value={inlinePrompt.value}
            onChange={(e) => setInlinePrompt({ ...inlinePrompt, value: e.target.value })}
            onKeyDown={(e) => {
              if (e.key === 'Escape') setInlinePrompt(null);
            }}
            placeholder="Enter name..."
            className="h-6 px-2 rounded border flex-1 text-[12px] font-mono-code"
            style={{
              backgroundColor: 'var(--bg-surface)',
              borderColor: 'var(--accent)',
              color: 'var(--text-primary)',
            }}
          />
          <button
            type="submit"
            className="h-6 px-2.5 rounded text-[11px] font-medium text-white cursor-pointer"
            style={{ backgroundColor: 'var(--accent)' }}
          >
            Confirm
          </button>
          <button
            type="button"
            onClick={() => setInlinePrompt(null)}
            className="h-6 px-2 rounded text-[11px]"
            style={{ color: 'var(--text-secondary)' }}
          >
            Cancel
          </button>
        </form>
      )}

      {/* Content Area */}
      {!connected ? (
        <div className="flex-1 flex flex-col items-center justify-center p-6 text-center bg-tech-grid">
          <div
            className="max-w-xs p-5 rounded-lg border space-y-2"
            style={{
              backgroundColor: 'var(--bg-surface)',
              borderColor: 'var(--border-subtle)',
            }}
          >
            <Server size={24} className="mx-auto" style={{ color: 'var(--accent)' }} />
            <div className="text-[13px] font-semibold">Not Connected</div>
            <p className="text-[12px]" style={{ color: 'var(--text-muted)' }}>
              Use the Quick Connect bar above, pick a server from Site Manager, or press{' '}
              <kbd className="font-mono-code px-1 rounded border" style={{ borderColor: 'var(--border-subtle)' }}>
                Ctrl+K
              </kbd>
              .
            </p>
          </div>
        </div>
      ) : (
        <div className="flex-1 min-h-0 overflow-auto" onContextMenu={(e) => openContextMenu(e, null)}>
          <table className="w-full border-collapse text-left text-[12px]">
            <thead
              className="sticky top-0 z-10 border-b text-[11px] font-medium"
              style={{
                backgroundColor: 'var(--bg-subtle)',
                borderColor: 'var(--border-subtle)',
                color: 'var(--text-secondary)',
              }}
            >
              <tr>
                <th className="py-1.5 pl-2.5 pr-2 cursor-pointer" onClick={() => toggleSort('name')}>
                  <span className="inline-flex items-center gap-1">
                    Name <ArrowUpDown size={10} className="opacity-50" />
                  </span>
                </th>
                <th className="py-1.5 px-2 w-[86px] text-right cursor-pointer" onClick={() => toggleSort('size')}>
                  <span className="inline-flex items-center justify-end gap-1">Size</span>
                </th>
                <th className="py-1.5 px-2 w-[132px] cursor-pointer hidden xl:table-cell" onClick={() => toggleSort('modTime')}>
                  Modified
                </th>
                <th className="py-1.5 pl-2 pr-2.5 w-[92px] cursor-pointer hidden lg:table-cell" onClick={() => toggleSort('permissions')}>
                  Perms
                </th>
              </tr>
            </thead>
            <tbody>
              {sortedEntries.length === 0 ? (
                <tr>
                  <td colSpan={4} className="py-10 text-center text-[12px]" style={{ color: 'var(--text-muted)' }}>
                    {loading ? 'Loading directory...' : 'Empty directory'}
                  </td>
                </tr>
              ) : (
                sortedEntries.map((entry, idx) => {
                  const isSelected = selectedSet.has(entry.path);
                  const cmpStatus = compareActive ? compareMap?.get(entry.name) : undefined;
                  return (
                    <tr
                      key={entry.path}
                      draggable
                      onDragStart={(e) => handleDragStart(e, entry)}
                      onDragEnd={handleDragEnd}
                      onClick={(e) => handleRowClick(e, entry, idx)}
                      onDoubleClick={() => handleRowDoubleClick(entry)}
                      onContextMenu={(e) => {
                        e.stopPropagation();
                        openContextMenu(e, entry);
                      }}
                      className="h-[26px] border-b cursor-default transition-colors"
                      style={{
                        borderColor: 'var(--border-subtle)',
                        backgroundColor: isSelected ? 'var(--bg-active)' : 'transparent',
                      }}
                    >
                      <td className="pl-2.5 pr-2 max-w-0">
                        <div className="flex items-center gap-2 min-w-0">
                          {renderFileIcon(entry)}
                          <span className="truncate font-medium" style={{ color: 'var(--text-primary)' }}>
                            {entry.name}
                          </span>
                          {entry.isSymlink && (
                            <span className="font-mono-code text-[10px]" style={{ color: 'var(--text-muted)' }}>
                              @
                            </span>
                          )}
                          {compareBadge(cmpStatus)}
                        </div>
                      </td>
                      <td
                        className="px-2 text-right font-mono-code text-[11px] tabular-nums whitespace-nowrap"
                        style={{ color: 'var(--text-secondary)' }}
                      >
                        {entry.isDir ? '—' : formatBytes(entry.size)}
                      </td>
                      <td
                        className="px-2 font-mono-code text-[11px] tabular-nums whitespace-nowrap hidden xl:table-cell"
                        style={{ color: 'var(--text-muted)' }}
                      >
                        {formatDate(entry.modTime)}
                      </td>
                      <td
                        className="pl-2 pr-2.5 font-mono-code text-[11px] whitespace-nowrap hidden lg:table-cell"
                        style={{ color: 'var(--text-muted)' }}
                      >
                        {entry.permissions}
                      </td>
                    </tr>
                  );
                })
              )}
            </tbody>
          </table>
        </div>
      )}

      {/* Drag-and-Drop Overlay Indicator */}
      {connected && (
        <div
          className="drop-overlay pointer-events-none absolute inset-2 z-20 rounded-md border-2 border-dashed items-center justify-center"
          style={{
            borderColor: 'var(--accent)',
            backgroundColor: 'var(--accent-subtle)',
          }}
        >
          <div
            className="px-4 py-2.5 rounded-md border text-[12px] font-medium flex items-center gap-2"
            style={{
              backgroundColor: 'var(--bg-surface)',
              borderColor: 'var(--accent)',
              color: 'var(--text-primary)',
              boxShadow: 'var(--shadow-modal)',
            }}
          >
            {kind === 'remote' ? (
              <>
                <Upload size={15} style={{ color: 'var(--accent)' }} />
                <span>Drop files or folders to upload to {cwd}</span>
              </>
            ) : (
              <>
                <Download size={15} style={{ color: 'var(--accent)' }} />
                <span>Drop remote files to download to {cwd}</span>
              </>
            )}
          </div>
        </div>
      )}

      {/* Context Menu */}
      {ctxMenu && (
        <div
          style={{
            left: ctxMenu.x,
            top: ctxMenu.y,
            backgroundColor: 'var(--bg-surface)',
            borderColor: 'var(--border-strong)',
            boxShadow: 'var(--shadow-modal)',
          }}
          className="fixed z-50 w-[200px] py-1 rounded-md border text-[12px]"
          onClick={(e) => e.stopPropagation()}
        >
          {ctxMenu.entry ? (
            <>
              <button
                type="button"
                onClick={() => {
                  const targets = selectedEntries.length > 0 ? selectedEntries : [ctxMenu.entry!];
                  setCtxMenu(null);
                  onTransferPrimary(targets);
                }}
                className="w-full px-3 py-1.5 text-left flex items-center gap-2 hover:bg-black/5 dark:hover:bg-white/10"
              >
                {kind === 'local' ? <Upload size={13} /> : <Download size={13} />}
                <span>{kind === 'local' ? 'Upload to Remote' : 'Download to Local'}</span>
              </button>

              {!ctxMenu.entry.isDir && isTextEditable(ctxMenu.entry.name, ctxMenu.entry.size) && (
                <button
                  type="button"
                  onClick={() => {
                    const target = ctxMenu.entry!;
                    setCtxMenu(null);
                    onEditFile(target);
                  }}
                  className="w-full px-3 py-1.5 text-left flex items-center gap-2 hover:bg-black/5 dark:hover:bg-white/10"
                >
                  <FileCode2 size={13} />
                  <span>Quick Edit</span>
                </button>
              )}

              <div className="my-1 border-t" style={{ borderColor: 'var(--border-subtle)' }} />
            </>
          ) : (
            <>
              <button
                type="button"
                onClick={() => {
                  setCtxMenu(null);
                  onRefresh();
                }}
                className="w-full px-3 py-1.5 text-left flex items-center gap-2 hover:bg-black/5 dark:hover:bg-white/10"
              >
                <RefreshCw size={13} />
                <span>Refresh</span>
              </button>
              <div className="my-1 border-t" style={{ borderColor: 'var(--border-subtle)' }} />
            </>
          )}

          <button
            type="button"
            onClick={() => {
              setCtxMenu(null);
              setInlinePrompt({ mode: 'mkdir', value: '' });
            }}
            className="w-full px-3 py-1.5 text-left flex items-center gap-2 hover:bg-black/5 dark:hover:bg-white/10"
          >
            <FolderPlus size={13} />
            <span>New Folder</span>
          </button>
          <button
            type="button"
            onClick={() => {
              setCtxMenu(null);
              setInlinePrompt({ mode: 'newfile', value: '' });
            }}
            className="w-full px-3 py-1.5 text-left flex items-center gap-2 hover:bg-black/5 dark:hover:bg-white/10"
          >
            <FilePlus2 size={13} />
            <span>New File</span>
          </button>

          {ctxMenu.entry && (
            <>
              <div className="my-1 border-t" style={{ borderColor: 'var(--border-subtle)' }} />
              <button
                type="button"
                onClick={() => {
                  const target = ctxMenu.entry!;
                  setCtxMenu(null);
                  setInlinePrompt({ mode: 'rename', target, value: target.name });
                }}
                className="w-full px-3 py-1.5 text-left flex items-center gap-2 hover:bg-black/5 dark:hover:bg-white/10"
              >
                <Pencil size={13} />
                <span>Rename</span>
              </button>

              {kind === 'remote' && onChmod && (
                <button
                  type="button"
                  onClick={() => {
                    const target = ctxMenu.entry!;
                    setCtxMenu(null);
                    onChmod(target);
                  }}
                  className="w-full px-3 py-1.5 text-left flex items-center gap-2 hover:bg-black/5 dark:hover:bg-white/10"
                >
                  <Shield size={13} />
                  <span>Permissions (Chmod)</span>
                </button>
              )}

              {kind === 'local' && onRevealLocal && (
                <button
                  type="button"
                  onClick={() => {
                    const target = ctxMenu.entry!;
                    setCtxMenu(null);
                    onRevealLocal(target);
                  }}
                  className="w-full px-3 py-1.5 text-left flex items-center gap-2 hover:bg-black/5 dark:hover:bg-white/10"
                >
                  <FolderOpen size={13} />
                  <span>Reveal in Explorer</span>
                </button>
              )}

              <button
                type="button"
                onClick={() => {
                  const p = ctxMenu.entry!.path;
                  setCtxMenu(null);
                  onCopyPath(p);
                }}
                className="w-full px-3 py-1.5 text-left flex items-center gap-2 hover:bg-black/5 dark:hover:bg-white/10"
              >
                <Copy size={13} />
                <span>Copy Path</span>
              </button>

              <button
                type="button"
                onClick={() => {
                  const target = ctxMenu.entry!;
                  setCtxMenu(null);
                  onProperties(target);
                }}
                className="w-full px-3 py-1.5 text-left flex items-center gap-2 hover:bg-black/5 dark:hover:bg-white/10"
              >
                <Info size={13} />
                <span>Properties</span>
              </button>

              <div className="my-1 border-t" style={{ borderColor: 'var(--border-subtle)' }} />
              <button
                type="button"
                onClick={() => {
                  const targets = selectedEntries.length > 0 ? selectedEntries : [ctxMenu.entry!];
                  setCtxMenu(null);
                  onDelete(targets);
                }}
                className="w-full px-3 py-1.5 text-left flex items-center gap-2 hover:bg-red-500/15"
                style={{ color: 'var(--danger)' }}
              >
                <Trash2 size={13} />
                <span>Delete {selectedEntries.length > 1 ? `(${selectedEntries.length})` : ''}</span>
              </button>
            </>
          )}
        </div>
      )}
    </section>
  );
};
