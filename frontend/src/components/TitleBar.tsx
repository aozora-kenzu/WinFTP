import React from 'react';
import {
  PanelLeft,
  Plus,
  X,
  Search,
  Columns2,
  PanelRight,
  GitCompareArrows,
  Sun,
  Moon,
  Monitor,
  Settings,
  Minus,
  Square,
  Copy,
  TerminalSquare,
  Info,
} from 'lucide-react';
import { session } from '../../wailsjs/go/models';
import { protocolShortLabel } from '../utils/format';

interface TitleBarProps {
  tabs: session.SessionInfo[];
  activeTabId: string;
  sidebarOpen: boolean;
  layoutMode: 'dual' | 'remote';
  compareActive: boolean;
  canOpenTerminal: boolean;
  terminalActive: boolean;
  updateAvailable: boolean;
  themeSetting: 'system' | 'light' | 'dark';
  isMaximized: boolean;
  onSelectTab: (id: string) => void;
  onNewTab: () => void;
  onCloseTab: (id: string) => void;
  onToggleSidebar: () => void;
  onToggleLayout: () => void;
  onToggleCompare: () => void;
  onOpenTerminal: () => void;
  onCycleTheme: () => void;
  onOpenCommandPalette: () => void;
  onOpenAbout: () => void;
  onOpenSettings: () => void;
  onMinimize: () => void;
  onToggleMaximize: () => void;
  onClose: () => void;
}

export const TitleBar: React.FC<TitleBarProps> = ({
  tabs,
  activeTabId,
  sidebarOpen,
  layoutMode,
  compareActive,
  canOpenTerminal,
  terminalActive,
  updateAvailable,
  themeSetting,
  isMaximized,
  onSelectTab,
  onNewTab,
  onCloseTab,
  onToggleSidebar,
  onToggleLayout,
  onToggleCompare,
  onOpenTerminal,
  onCycleTheme,
  onOpenCommandPalette,
  onOpenAbout,
  onOpenSettings,
  onMinimize,
  onToggleMaximize,
  onClose,
}) => {
  const ThemeIcon = themeSetting === 'dark' ? Moon : themeSetting === 'light' ? Sun : Monitor;
  const themeLabel =
    themeSetting === 'dark' ? 'Obsidian Dark' : themeSetting === 'light' ? 'Paper Light' : 'System Theme';

  return (
    <header
      onDoubleClick={(e) => {
        if ((e.target as HTMLElement).closest('.no-drag')) return;
        onToggleMaximize();
      }}
      className="drag-region h-[38px] shrink-0 flex items-center justify-between px-2 border-b select-none"
      style={{
        backgroundColor: 'var(--bg-subtle)',
        borderColor: 'var(--border-subtle)',
      }}
    >
      {/* Left: Brand + Sidebar toggle + Integrated Tabs */}
      <div className="flex items-center gap-1.5 min-w-0 flex-1 overflow-hidden">
        <div className="flex items-center gap-1.5 px-1.5 shrink-0">
          <svg width="16" height="16" viewBox="0 0 24 24" fill="none" aria-hidden="true">
            <rect width="24" height="24" rx="5" fill="var(--accent)" />
            <path
              d="M6 9.5H17M14 6.5L17 9.5L14 12.5"
              stroke="#FFFFFF"
              strokeWidth="2"
              strokeLinecap="round"
              strokeLinejoin="round"
            />
            <path
              d="M18 14.5H7M10 11.5L7 14.5L10 17.5"
              stroke="#C8DCFF"
              strokeWidth="2"
              strokeLinecap="round"
              strokeLinejoin="round"
            />
          </svg>
          <span className="text-[12px] font-semibold tracking-tight" style={{ color: 'var(--text-primary)' }}>
            WinFTP
          </span>
        </div>

        <button
          type="button"
          onClick={onToggleSidebar}
          title="Toggle Site Manager (Ctrl+B)"
          className="no-drag h-6 w-6 rounded flex items-center justify-center transition-colors shrink-0"
          style={{
            backgroundColor: sidebarOpen ? 'var(--bg-hover)' : 'transparent',
            color: sidebarOpen ? 'var(--text-primary)' : 'var(--text-secondary)',
          }}
        >
          <PanelLeft size={14} />
        </button>

        <div className="h-4 w-px mx-0.5 shrink-0" style={{ backgroundColor: 'var(--border-subtle)' }} />

        {/* Multi-Tab Strip */}
        <div className="no-drag flex items-center gap-1 overflow-x-auto min-w-0 py-0.5">
          {tabs.map((tab) => {
            const active = tab.id === activeTabId;
            return (
              <div
                key={tab.id}
                onClick={() => onSelectTab(tab.id)}
                className="group flex items-center gap-1.5 h-[26px] px-2.5 rounded text-[12px] cursor-pointer shrink-0 max-w-[190px] border transition-colors"
                style={{
                  backgroundColor: active ? 'var(--bg-surface)' : 'transparent',
                  borderColor: active ? 'var(--border-subtle)' : 'transparent',
                  color: active ? 'var(--text-primary)' : 'var(--text-secondary)',
                }}
              >
                <span
                  className="w-1.5 h-1.5 rounded-full shrink-0"
                  style={{
                    backgroundColor: tab.connected ? 'var(--success)' : 'var(--text-muted)',
                  }}
                />
                {tab.protocol && (
                  <span
                    className="font-mono-code text-[10px] px-1 py-px rounded uppercase shrink-0"
                    style={{
                      backgroundColor: active ? 'var(--accent-subtle)' : 'var(--bg-hover)',
                      color: active ? 'var(--accent)' : 'var(--text-muted)',
                    }}
                  >
                    {protocolShortLabel(tab.protocol)}
                  </span>
                )}
                <span className="truncate font-medium">{tab.label || 'New Tab'}</span>
                {tabs.length > 1 && (
                  <button
                    type="button"
                    onClick={(e) => {
                      e.stopPropagation();
                      onCloseTab(tab.id);
                    }}
                    title="Close Tab"
                    className="opacity-60 hover:opacity-100 rounded p-0.5 shrink-0"
                  >
                    <X size={11} />
                  </button>
                )}
              </div>
            );
          })}

          <button
            type="button"
            onClick={onNewTab}
            title="New Tab (Ctrl+T)"
            className="h-6 w-6 rounded flex items-center justify-center shrink-0 hover:opacity-90 transition-colors"
            style={{ color: 'var(--text-secondary)' }}
          >
            <Plus size={14} />
          </button>
        </div>
      </div>

      {/* Right: Command Palette, Layout, Compare, Theme, Settings, Window Controls */}
      <div className="no-drag flex items-center gap-1 shrink-0 pl-2">
        <button
          type="button"
          onClick={onOpenCommandPalette}
          title="Command Palette (Ctrl+K)"
          className="h-6 px-2 rounded border text-[11px] flex items-center gap-1.5 transition-colors"
          style={{
            backgroundColor: 'var(--bg-surface)',
            borderColor: 'var(--border-subtle)',
            color: 'var(--text-secondary)',
          }}
        >
          <Search size={11} />
          <span className="hidden sm:inline">Commands</span>
          <kbd
            className="font-mono-code text-[10px] px-1 rounded"
            style={{ backgroundColor: 'var(--bg-subtle)', color: 'var(--text-muted)' }}
          >
            Ctrl+K
          </kbd>
        </button>

        <button
          type="button"
          onClick={onToggleLayout}
          title={layoutMode === 'dual' ? 'Switch to Remote-Only View (Ctrl+Shift+D)' : 'Switch to Dual-Pane View (Ctrl+Shift+D)'}
          className="h-6 px-2 rounded border text-[11px] flex items-center gap-1 transition-colors"
          style={{
            backgroundColor: layoutMode === 'remote' ? 'var(--accent-subtle)' : 'transparent',
            borderColor: layoutMode === 'remote' ? 'var(--accent)' : 'transparent',
            color: layoutMode === 'remote' ? 'var(--accent)' : 'var(--text-secondary)',
          }}
        >
          {layoutMode === 'dual' ? <Columns2 size={13} /> : <PanelRight size={13} />}
          <span className="hidden md:inline">{layoutMode === 'dual' ? 'Dual' : 'Remote'}</span>
        </button>

        <button
          type="button"
          onClick={onToggleCompare}
          title="Toggle Directory Compare (Ctrl+Shift+C)"
          className="h-6 px-2 rounded border text-[11px] flex items-center gap-1 transition-colors"
          style={{
            backgroundColor: compareActive ? 'var(--accent-subtle)' : 'transparent',
            borderColor: compareActive ? 'var(--accent)' : 'transparent',
            color: compareActive ? 'var(--accent)' : 'var(--text-secondary)',
          }}
        >
          <GitCompareArrows size={13} />
          <span className="hidden md:inline">Compare</span>
        </button>

        {canOpenTerminal && (
          <button
            type="button"
            onClick={onOpenTerminal}
            title="SSH Terminal (Ctrl+`)"
            className="h-6 px-2 rounded border text-[11px] flex items-center gap-1 transition-colors cursor-pointer"
            style={{
              backgroundColor: terminalActive ? 'var(--accent-subtle)' : 'transparent',
              borderColor: terminalActive ? 'var(--accent)' : 'transparent',
              color: terminalActive ? 'var(--accent)' : 'var(--text-secondary)',
            }}
          >
            <TerminalSquare size={13} />
            <span className="hidden md:inline">Terminal</span>
          </button>
        )}

        <button
          type="button"
          onClick={onCycleTheme}
          title={`${themeLabel} — Click to switch`}
          className="h-6 w-6 rounded flex items-center justify-center transition-colors"
          style={{ color: 'var(--text-secondary)' }}
        >
          <ThemeIcon size={13} />
        </button>

        <button
          type="button"
          onClick={onOpenAbout}
          title={updateAvailable ? 'About WinFTP (Update Available!)' : 'About WinFTP'}
          className="h-6 w-6 rounded flex items-center justify-center transition-colors relative cursor-pointer"
          style={{ color: 'var(--text-secondary)' }}
        >
          <Info size={13} />
          {updateAvailable && (
            <span
              className="absolute top-1 right-1 w-1.5 h-1.5 rounded-full"
              style={{ backgroundColor: 'var(--accent)' }}
            />
          )}
        </button>

        <button
          type="button"
          onClick={onOpenSettings}
          title="Settings"
          className="h-6 w-6 rounded flex items-center justify-center transition-colors"
          style={{ color: 'var(--text-secondary)' }}
        >
          <Settings size={13} />
        </button>

        <div className="h-4 w-px mx-1" style={{ backgroundColor: 'var(--border-subtle)' }} />

        {/* Native-style Windows Caption Buttons */}
        <button
          type="button"
          onClick={onMinimize}
          title="Minimize"
          className="h-7 w-8 rounded flex items-center justify-center hover:bg-black/5 dark:hover:bg-white/10"
          style={{ color: 'var(--text-secondary)' }}
        >
          <Minus size={13} />
        </button>
        <button
          type="button"
          onClick={onToggleMaximize}
          title={isMaximized ? 'Restore' : 'Maximize'}
          className="h-7 w-8 rounded flex items-center justify-center hover:bg-black/5 dark:hover:bg-white/10"
          style={{ color: 'var(--text-secondary)' }}
        >
          {isMaximized ? <Copy size={11} /> : <Square size={11} />}
        </button>
        <button
          type="button"
          onClick={onClose}
          title="Close WinFTP"
          className="h-7 w-8 rounded flex items-center justify-center hover:bg-red-600 hover:text-white transition-colors"
          style={{ color: 'var(--text-secondary)' }}
        >
          <X size={14} />
        </button>
      </div>
    </header>
  );
};
