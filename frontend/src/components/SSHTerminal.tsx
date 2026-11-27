import React, { useEffect, useRef, useState } from 'react';
import { Terminal } from '@xterm/xterm';
import { FitAddon } from '@xterm/addon-fit';
import { WebLinksAddon } from '@xterm/addon-web-links';
import '@xterm/xterm/css/xterm.css';
import { Copy, ClipboardPaste, RotateCw, Trash2, FolderSync, TerminalSquare } from 'lucide-react';
import { EventsOn } from '../../wailsjs/runtime/runtime';
import * as AppAPI from '../../wailsjs/go/main/App';
import { TerminalClosedEvent, TerminalDataEvent } from '../types';

interface SSHTerminalProps {
  sessionId: string;
  connected: boolean;
  visible: boolean;
  resolvedTheme: 'light' | 'dark';
  initialDir?: string;
  hostLabel?: string;
  mode: 'full' | 'drawer';
  syncDirPath?: string;
}

const PAPER_THEME = {
  background: '#FAF9F7',
  foreground: '#18181B',
  cursor: '#084CCF',
  cursorAccent: '#FFFFFF',
  selectionBackground: 'rgba(8, 76, 207, 0.22)',
  black: '#18181B',
  red: '#DC2626',
  green: '#16A34A',
  yellow: '#D97706',
  blue: '#084CCF',
  magenta: '#7C3AED',
  cyan: '#0D9488',
  white: '#E4E4E7',
  brightBlack: '#71717A',
  brightRed: '#EF4444',
  brightGreen: '#22C55E',
  brightYellow: '#F59E0B',
  brightBlue: '#2563EB',
  brightMagenta: '#8B5CF6',
  brightCyan: '#14B8A6',
  brightWhite: '#FFFFFF',
};

const OBSIDIAN_THEME = {
  background: '#111318',
  foreground: '#ECEEF2',
  cursor: '#4B8BFF',
  cursorAccent: '#111318',
  selectionBackground: 'rgba(75, 139, 255, 0.28)',
  black: '#1D212A',
  red: '#EF4444',
  green: '#22C55E',
  yellow: '#F59E0B',
  blue: '#4B8BFF',
  magenta: '#A78BFA',
  cyan: '#2DD4BF',
  white: '#D4D4D8',
  brightBlack: '#6C7385',
  brightRed: '#F87171',
  brightGreen: '#4ADE80',
  brightYellow: '#FBBF24',
  brightBlue: '#60A5FA',
  brightMagenta: '#C4B5FD',
  brightCyan: '#5EEAD4',
  brightWhite: '#FFFFFF',
};

function decodeBase64Bytes(b64: string): Uint8Array {
  const bin = atob(b64);
  const out = new Uint8Array(bin.length);
  for (let i = 0; i < bin.length; i++) {
    out[i] = bin.charCodeAt(i);
  }
  return out;
}

export const SSHTerminal: React.FC<SSHTerminalProps> = ({
  sessionId,
  connected,
  visible,
  resolvedTheme,
  initialDir,
  hostLabel,
  mode,
  syncDirPath,
}) => {
  const containerRef = useRef<HTMLDivElement>(null);
  const termRef = useRef<Terminal | null>(null);
  const fitRef = useRef<FitAddon | null>(null);
  const openedOnceRef = useRef(false);
  const [shellClosed, setShellClosed] = useState(false);
  const [opening, setOpening] = useState(false);

  const visibleRef = useRef(visible);
  visibleRef.current = visible;
  const connectedRef = useRef(connected);
  connectedRef.current = connected;
  const initialDirRef = useRef(initialDir);
  initialDirRef.current = initialDir;

  const openShellSession = async (forceReset = false) => {
    if (!connectedRef.current || !termRef.current || !fitRef.current) return;
    if (forceReset) {
      openedOnceRef.current = false;
      setShellClosed(false);
    }
    if (openedOnceRef.current) return;

    openedOnceRef.current = true;
    setOpening(true);
    try {
      fitRef.current.fit();
      const cols = termRef.current.cols || 80;
      const rows = termRef.current.rows || 24;
      await AppAPI.TerminalOpen(sessionId, cols, rows, initialDirRef.current || '');
      setShellClosed(false);
      termRef.current.focus();
    } catch (err) {
      openedOnceRef.current = false;
      termRef.current?.writeln(`\r\n\x1b[31m[WinFTP SSH Error] ${String(err)}\x1b[0m`);
    } finally {
      setOpening(false);
    }
  };

  // Mount xterm instance once per sessionId
  useEffect(() => {
    const el = containerRef.current;
    if (!el) return;

    const term = new Terminal({
      fontFamily: '"JetBrains Mono", ui-monospace, SFMono-Regular, Menlo, Consolas, monospace',
      fontSize: 13,
      lineHeight: 1.35,
      cursorBlink: true,
      scrollback: 5000,
      theme: resolvedTheme === 'dark' ? OBSIDIAN_THEME : PAPER_THEME,
      allowProposedApi: true,
    });
    const fitAddon = new FitAddon();
    const linksAddon = new WebLinksAddon();
    term.loadAddon(fitAddon);
    term.loadAddon(linksAddon);
    term.open(el);

    termRef.current = term;
    fitRef.current = fitAddon;

    term.attachCustomKeyEventHandler((ev) => {
      if (ev.type !== 'keydown') return true;
      const key = ev.key.toLowerCase();
      if ((ev.ctrlKey || ev.metaKey) && ev.shiftKey && key === 'c') {
        const sel = term.getSelection();
        if (sel) void navigator.clipboard.writeText(sel);
        return false;
      }
      if ((ev.ctrlKey || ev.metaKey) && key === 'c' && term.hasSelection()) {
        void navigator.clipboard.writeText(term.getSelection());
        term.clearSelection();
        return false;
      }
      if ((ev.ctrlKey || ev.metaKey) && ev.shiftKey && key === 'v') {
        void navigator.clipboard.readText().then((txt) => {
          if (txt) void AppAPI.TerminalWrite(sessionId, txt);
        });
        return false;
      }
      return true;
    });

    const onDataDisposable = term.onData((data) => {
      if (connectedRef.current) {
        void AppAPI.TerminalWrite(sessionId, data);
      }
    });

    const offData = EventsOn('terminal:data', (ev: TerminalDataEvent) => {
      if (ev?.sessionId === sessionId && ev.dataB64) {
        term.write(decodeBase64Bytes(ev.dataB64));
      }
    });

    const offClosed = EventsOn('terminal:closed', (ev: TerminalClosedEvent) => {
      if (ev?.sessionId === sessionId) {
        setShellClosed(true);
        openedOnceRef.current = false;
        term.writeln(`\r\n\x1b[33m[${ev.reason || 'SSH shell closed'}]\x1b[0m`);
      }
    });

    let resizeTimer: number | undefined;
    const ro = new ResizeObserver(() => {
      if (!visibleRef.current) return;
      window.clearTimeout(resizeTimer);
      resizeTimer = window.setTimeout(() => {
        if (!fitRef.current || !termRef.current) return;
        try {
          fitRef.current.fit();
          if (openedOnceRef.current && connectedRef.current) {
            void AppAPI.TerminalResize(sessionId, termRef.current.cols, termRef.current.rows);
          }
        } catch {
          // ignore fit error when hidden
        }
      }, 40);
    });
    ro.observe(el);

    return () => {
      window.clearTimeout(resizeTimer);
      ro.disconnect();
      offData();
      offClosed();
      onDataDisposable.dispose();
      term.dispose();
      termRef.current = null;
      fitRef.current = null;
      openedOnceRef.current = false;
    };
  }, [sessionId]);

  // Sync xterm theme when Paper Light / Obsidian Dark changes
  useEffect(() => {
    if (termRef.current) {
      termRef.current.options.theme = resolvedTheme === 'dark' ? OBSIDIAN_THEME : PAPER_THEME;
    }
  }, [resolvedTheme]);

  // Reset state if disconnected
  useEffect(() => {
    if (!connected) {
      openedOnceRef.current = false;
      setShellClosed(false);
    }
  }, [connected]);

  // Open shell and refit whenever terminal becomes visible & connected
  useEffect(() => {
    if (!visible || !connected || !termRef.current || !fitRef.current) return;
    const id = window.setTimeout(() => {
      if (!fitRef.current || !termRef.current) return;
      fitRef.current.fit();
      if (!openedOnceRef.current && !shellClosed) {
        void openShellSession(false);
      } else {
        void AppAPI.TerminalResize(sessionId, termRef.current.cols, termRef.current.rows);
        termRef.current.focus();
      }
    }, 30);
    return () => window.clearTimeout(id);
  }, [visible, connected, sessionId]);

  const handleCopy = () => {
    const sel = termRef.current?.getSelection();
    if (sel) void navigator.clipboard.writeText(sel);
  };

  const handlePaste = async () => {
    const txt = await navigator.clipboard.readText();
    if (txt && connected) {
      await AppAPI.TerminalWrite(sessionId, txt);
      termRef.current?.focus();
    }
  };

  const handleSyncDir = async () => {
    if (!syncDirPath || !connected) return;
    const escaped = syncDirPath.replace(/'/g, `'\\''`);
    await AppAPI.TerminalWrite(sessionId, `cd '${escaped}'\n`);
    termRef.current?.focus();
  };

  return (
    <div
      className="h-full w-full flex flex-col min-h-0"
      style={{ backgroundColor: resolvedTheme === 'dark' ? '#111318' : '#FAF9F7' }}
    >
      {/* Terminal Toolbar */}
      <div
        className="h-8 px-2.5 border-b flex items-center justify-between text-[11px] shrink-0"
        style={{
          backgroundColor: 'var(--bg-subtle)',
          borderColor: 'var(--border-subtle)',
          color: 'var(--text-secondary)',
        }}
      >
        <div className="flex items-center gap-2 min-w-0">
          <TerminalSquare size={13} style={{ color: connected ? 'var(--accent)' : 'var(--text-muted)' }} />
          <span className="font-mono-code truncate font-medium" style={{ color: 'var(--text-primary)' }}>
            {hostLabel || 'SSH Shell'}
          </span>
          {mode === 'full' && (
            <span
              className="font-mono-code text-[10px] px-1.5 py-px rounded"
              style={{
                backgroundColor: connected && !shellClosed ? 'var(--success-subtle)' : 'var(--bg-hover)',
                color: connected && !shellClosed ? 'var(--success)' : 'var(--text-muted)',
              }}
            >
              {opening ? 'OPENING' : shellClosed ? 'CLOSED' : connected ? 'LIVE PTY' : 'OFFLINE'}
            </span>
          )}
        </div>

        <div className="flex items-center gap-1 shrink-0">
          {syncDirPath && connected && (
            <button
              type="button"
              onClick={handleSyncDir}
              title={`cd '${syncDirPath}'`}
              className="h-6 px-2 rounded border text-[11px] flex items-center gap-1 cursor-pointer"
              style={{
                backgroundColor: 'var(--bg-surface)',
                borderColor: 'var(--border-subtle)',
                color: 'var(--text-primary)',
              }}
            >
              <FolderSync size={11} style={{ color: 'var(--accent)' }} />
              <span>cd Remote Dir</span>
            </button>
          )}
          <button
            type="button"
            onClick={handleCopy}
            title="Copy Selection (Ctrl+Shift+C)"
            className="h-6 px-2 rounded flex items-center gap-1 hover:bg-black/5 dark:hover:bg-white/10 cursor-pointer"
          >
            <Copy size={11} />
            <span className="hidden sm:inline">Copy</span>
          </button>
          <button
            type="button"
            onClick={handlePaste}
            disabled={!connected}
            title="Paste (Ctrl+Shift+V)"
            className="h-6 px-2 rounded flex items-center gap-1 hover:bg-black/5 dark:hover:bg-white/10 disabled:opacity-40 cursor-pointer"
          >
            <ClipboardPaste size={11} />
            <span className="hidden sm:inline">Paste</span>
          </button>
          <button
            type="button"
            onClick={() => termRef.current?.clear()}
            title="Clear Screen"
            className="h-6 px-2 rounded flex items-center gap-1 hover:bg-black/5 dark:hover:bg-white/10 cursor-pointer"
          >
            <Trash2 size={11} />
            <span className="hidden sm:inline">Clear</span>
          </button>
          {connected && shellClosed && (
            <button
              type="button"
              onClick={() => openShellSession(true)}
              className="h-6 px-2.5 rounded text-white text-[11px] font-medium flex items-center gap-1 cursor-pointer"
              style={{ backgroundColor: 'var(--accent)' }}
            >
              <RotateCw size={11} />
              <span>Reconnect Shell</span>
            </button>
          )}
        </div>
      </div>

      {/* xterm.js Canvas */}
      <div
        ref={containerRef}
        onClick={() => termRef.current?.focus()}
        className="flex-1 min-h-0 p-1.5 overflow-hidden select-text"
      />
    </div>
  );
};
