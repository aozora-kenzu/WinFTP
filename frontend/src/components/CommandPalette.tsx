import React, { useEffect, useMemo, useState } from 'react';
import { Search, Server, Terminal, TerminalSquare, Columns2, GitCompareArrows, SunMoon, Plus, RefreshCw, Info, Download } from 'lucide-react';
import { storage } from '../../wailsjs/go/models';
import { protocolShortLabel } from '../utils/format';

export interface PaletteCommand {
  id: string;
  label: string;
  group: string;
  shortcut?: string;
  icon: React.ReactNode;
  action: () => void;
}

interface CommandPaletteProps {
  sites: storage.SiteProfile[];
  canOpenTerminal?: boolean;
  onConnectSite: (site: storage.SiteProfile) => void;
  onNewTab: () => void;
  onToggleLayout: () => void;
  onToggleCompare: () => void;
  onOpenTerminal: () => void;
  onCycleTheme: () => void;
  onToggleDrawer: () => void;
  onToggleSidebar: () => void;
  onRefreshActive: () => void;
  onOpenAbout: () => void;
  onCheckUpdates: () => void;
  onOpenSettings: () => void;
  onNewSite: () => void;
  onClose: () => void;
}

export const CommandPalette: React.FC<CommandPaletteProps> = ({
  sites,
  canOpenTerminal,
  onConnectSite,
  onNewTab,
  onToggleLayout,
  onToggleCompare,
  onOpenTerminal,
  onCycleTheme,
  onToggleDrawer,
  onToggleSidebar,
  onRefreshActive,
  onOpenAbout,
  onCheckUpdates,
  onOpenSettings,
  onNewSite,
  onClose,
}) => {
  const [query, setQuery] = useState('');
  const [selectedIdx, setSelectedIdx] = useState(0);

  const items = useMemo<PaletteCommand[]>(() => {
    const cmds: PaletteCommand[] = [
      {
        id: 'cmd-new-tab',
        label: 'New Connection Tab',
        group: 'Workspace',
        shortcut: 'Ctrl+T',
        icon: <Plus size={14} />,
        action: onNewTab,
      },
      {
        id: 'cmd-new-site',
        label: 'Create New Site Profile',
        group: 'Sites',
        icon: <Server size={14} />,
        action: onNewSite,
      },
      ...(canOpenTerminal
        ? [
            {
              id: 'cmd-open-ssh-terminal',
              label: 'Open SSH Terminal',
              group: 'View',
              shortcut: 'Ctrl+`',
              icon: <TerminalSquare size={14} />,
              action: onOpenTerminal,
            },
          ]
        : []),
      {
        id: 'cmd-toggle-layout',
        label: 'Toggle Dual-Pane / Remote-Only Layout',
        group: 'View',
        shortcut: 'Ctrl+Shift+D',
        icon: <Columns2 size={14} />,
        action: onToggleLayout,
      },
      {
        id: 'cmd-toggle-compare',
        label: 'Toggle Directory Compare',
        group: 'View',
        shortcut: 'Ctrl+Shift+C',
        icon: <GitCompareArrows size={14} />,
        action: onToggleCompare,
      },
      {
        id: 'cmd-toggle-sidebar',
        label: 'Toggle Site Manager Sidebar',
        group: 'View',
        shortcut: 'Ctrl+B',
        icon: <Server size={14} />,
        action: onToggleSidebar,
      },
      {
        id: 'cmd-toggle-drawer',
        label: 'Toggle Transfers & Activity Log Drawer',
        group: 'View',
        shortcut: 'Ctrl+J',
        icon: <Terminal size={14} />,
        action: onToggleDrawer,
      },
      {
        id: 'cmd-cycle-theme',
        label: 'Switch Theme (System / Paper Light / Obsidian Dark)',
        group: 'Appearance',
        icon: <SunMoon size={14} />,
        action: onCycleTheme,
      },
      {
        id: 'cmd-refresh',
        label: 'Refresh Active Directory',
        group: 'Actions',
        shortcut: 'F5',
        icon: <RefreshCw size={14} />,
        action: onRefreshActive,
      },
      {
        id: 'cmd-check-updates',
        label: 'Check for App Updates',
        group: 'Application',
        icon: <Download size={14} />,
        action: onCheckUpdates,
      },
      {
        id: 'cmd-about',
        label: 'About WinFTP',
        group: 'Application',
        icon: <Info size={14} />,
        action: onOpenAbout,
      },
      {
        id: 'cmd-settings',
        label: 'Open Settings',
        group: 'Application',
        icon: <Terminal size={14} />,
        action: onOpenSettings,
      },
    ];

    for (const s of sites) {
      cmds.push({
        id: `site-${s.id}`,
        label: `Connect: ${s.name} (${protocolShortLabel(s.protocol)} · ${s.host})`,
        group: s.group || 'Saved Sites',
        icon: <Server size={14} style={{ color: s.color || 'var(--accent)' }} />,
        action: () => onConnectSite(s),
      });
    }

    const q = query.trim().toLowerCase();
    if (!q) return cmds;
    return cmds.filter(
      (c) => c.label.toLowerCase().includes(q) || c.group.toLowerCase().includes(q),
    );
  }, [
    sites,
    canOpenTerminal,
    query,
    onConnectSite,
    onNewTab,
    onToggleLayout,
    onToggleCompare,
    onOpenTerminal,
    onCycleTheme,
    onToggleDrawer,
    onToggleSidebar,
    onRefreshActive,
    onOpenAbout,
    onCheckUpdates,
    onOpenSettings,
    onNewSite,
  ]);

  useEffect(() => {
    setSelectedIdx(0);
  }, [query]);

  const handleKeyDown = (e: React.KeyboardEvent) => {
    if (e.key === 'Escape') {
      e.preventDefault();
      onClose();
    } else if (e.key === 'ArrowDown') {
      e.preventDefault();
      setSelectedIdx((i) => Math.min(items.length - 1, i + 1));
    } else if (e.key === 'ArrowUp') {
      e.preventDefault();
      setSelectedIdx((i) => Math.max(0, i - 1));
    } else if (e.key === 'Enter' && items[selectedIdx]) {
      e.preventDefault();
      items[selectedIdx].action();
      onClose();
    }
  };

  return (
    <div
      className="fixed inset-0 z-50 flex items-start justify-center pt-20 bg-black/45 p-4"
      onClick={onClose}
    >
      <div
        onClick={(e) => e.stopPropagation()}
        onKeyDown={handleKeyDown}
        className="w-full max-w-xl rounded-lg border overflow-hidden"
        style={{
          backgroundColor: 'var(--bg-surface)',
          borderColor: 'var(--border-strong)',
          boxShadow: 'var(--shadow-modal)',
        }}
      >
        <div
          className="h-11 px-3 border-b flex items-center gap-2"
          style={{ borderColor: 'var(--border-subtle)' }}
        >
          <Search size={15} style={{ color: 'var(--text-muted)' }} />
          <input
            autoFocus
            type="text"
            value={query}
            onChange={(e) => setQuery(e.target.value)}
            placeholder="Type a command or search saved servers..."
            className="flex-1 bg-transparent border-none outline-none text-[13px]"
            style={{ color: 'var(--text-primary)' }}
          />
          <kbd
            className="font-mono-code text-[10px] px-1.5 py-0.5 rounded border"
            style={{ borderColor: 'var(--border-subtle)', color: 'var(--text-muted)' }}
          >
            ESC
          </kbd>
        </div>

        <div className="max-h-80 overflow-y-auto p-1.5">
          {items.length === 0 ? (
            <div className="py-8 text-center text-[12px]" style={{ color: 'var(--text-muted)' }}>
              No matching commands or servers
            </div>
          ) : (
            items.map((item, idx) => {
              const active = idx === selectedIdx;
              return (
                <button
                  key={item.id}
                  type="button"
                  onMouseEnter={() => setSelectedIdx(idx)}
                  onClick={() => {
                    item.action();
                    onClose();
                  }}
                  className="w-full px-2.5 py-2 rounded flex items-center justify-between text-left text-[12px] cursor-pointer"
                  style={{
                    backgroundColor: active ? 'var(--bg-active)' : 'transparent',
                    color: 'var(--text-primary)',
                  }}
                >
                  <div className="flex items-center gap-2.5 min-w-0">
                    <span style={{ color: 'var(--text-secondary)' }}>{item.icon}</span>
                    <span className="truncate font-medium">{item.label}</span>
                  </div>
                  <div className="flex items-center gap-2 shrink-0 pl-2">
                    <span className="text-[10px]" style={{ color: 'var(--text-muted)' }}>
                      {item.group}
                    </span>
                    {item.shortcut && (
                      <kbd
                        className="font-mono-code text-[10px] px-1.5 py-0.5 rounded border"
                        style={{
                          backgroundColor: 'var(--bg-subtle)',
                          borderColor: 'var(--border-subtle)',
                          color: 'var(--text-muted)',
                        }}
                      >
                        {item.shortcut}
                      </kbd>
                    )}
                  </div>
                </button>
              );
            })
          )}
        </div>
      </div>
    </div>
  );
};
