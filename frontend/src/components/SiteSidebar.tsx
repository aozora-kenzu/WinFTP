import React, { useMemo, useState } from 'react';
import {
  Plus,
  Search,
  Server,
  ChevronRight,
  ChevronDown,
  Pencil,
  Trash2,
  Lock,
  LockOpen,
  Upload,
  Download,
} from 'lucide-react';
import { storage } from '../../wailsjs/go/models';
import { protocolShortLabel } from '../utils/format';

interface SiteSidebarProps {
  sites: storage.SiteProfile[];
  vaultStatus: storage.VaultStatus | null;
  activeSiteId?: string;
  onConnectSite: (site: storage.SiteProfile) => void;
  onConnectSiteNewTab: (site: storage.SiteProfile) => void;
  onNewSite: () => void;
  onEditSite: (site: storage.SiteProfile) => void;
  onDeleteSite: (site: storage.SiteProfile) => void;
  onImportSites: () => void;
  onExportSites: () => void;
  onLockVault: () => void;
  onUnlockVault: () => void;
}

export const SiteSidebar: React.FC<SiteSidebarProps> = ({
  sites,
  vaultStatus,
  activeSiteId,
  onConnectSite,
  onConnectSiteNewTab,
  onNewSite,
  onEditSite,
  onDeleteSite,
  onImportSites,
  onExportSites,
  onLockVault,
  onUnlockVault,
}) => {
  const [query, setQuery] = useState('');
  const [collapsedGroups, setCollapsedGroups] = useState<Record<string, boolean>>({});

  const grouped = useMemo(() => {
    const q = query.trim().toLowerCase();
    const filtered = sites.filter((s) => {
      if (!q) return true;
      return (
        s.name.toLowerCase().includes(q) ||
        s.host.toLowerCase().includes(q) ||
        (s.group || '').toLowerCase().includes(q)
      );
    });

    const map = new Map<string, storage.SiteProfile[]>();
    for (const s of filtered) {
      const grp = s.group?.trim() || 'Servers';
      const arr = map.get(grp) || [];
      arr.push(s);
      map.set(grp, arr);
    }
    return Array.from(map.entries());
  }, [sites, query]);

  const toggleGroup = (g: string) => {
    setCollapsedGroups((prev) => ({ ...prev, [g]: !prev[g] }));
  };

  return (
    <aside
      className="w-[244px] shrink-0 flex flex-col border-r h-full select-none"
      style={{
        backgroundColor: 'var(--bg-subtle)',
        borderColor: 'var(--border-subtle)',
      }}
    >
      {/* Header */}
      <div
        className="h-9 px-2.5 flex items-center justify-between border-b shrink-0"
        style={{ borderColor: 'var(--border-subtle)' }}
      >
        <span className="text-[11px] font-semibold uppercase tracking-wider" style={{ color: 'var(--text-secondary)' }}>
          Site Manager
        </span>
        <div className="flex items-center gap-1">
          <button
            type="button"
            onClick={onImportSites}
            title="Import Sites (JSON)"
            className="h-6 w-6 rounded flex items-center justify-center hover:bg-black/5 dark:hover:bg-white/10"
            style={{ color: 'var(--text-secondary)' }}
          >
            <Download size={13} />
          </button>
          <button
            type="button"
            onClick={onExportSites}
            title="Export Sites (JSON)"
            className="h-6 w-6 rounded flex items-center justify-center hover:bg-black/5 dark:hover:bg-white/10"
            style={{ color: 'var(--text-secondary)' }}
          >
            <Upload size={13} />
          </button>
          <button
            type="button"
            onClick={onNewSite}
            title="Add New Server Profile"
            className="h-6 px-2 rounded text-[11px] font-medium text-white flex items-center gap-1 cursor-pointer"
            style={{ backgroundColor: 'var(--accent)' }}
          >
            <Plus size={12} />
            <span>Add</span>
          </button>
        </div>
      </div>

      {/* Search */}
      <div className="p-2 border-b shrink-0" style={{ borderColor: 'var(--border-subtle)' }}>
        <div className="relative">
          <Search
            size={12}
            className="absolute left-2 top-1/2 -translate-y-1/2"
            style={{ color: 'var(--text-muted)' }}
          />
          <input
            type="text"
            value={query}
            onChange={(e) => setQuery(e.target.value)}
            placeholder="Filter servers..."
            className="w-full h-[26px] pl-6 pr-2 rounded border text-[12px]"
            style={{
              backgroundColor: 'var(--bg-surface)',
              borderColor: 'var(--border-subtle)',
              color: 'var(--text-primary)',
            }}
          />
        </div>
      </div>

      {/* Site List */}
      <div className="flex-1 overflow-y-auto p-1.5 space-y-2">
        {vaultStatus?.locked ? (
          <div className="p-3 rounded border text-center space-y-2" style={{ backgroundColor: 'var(--bg-surface)', borderColor: 'var(--border-subtle)' }}>
            <Lock size={18} className="mx-auto" style={{ color: 'var(--warning)' }} />
            <div className="text-[12px] font-medium">Vault Locked</div>
            <p className="text-[11px]" style={{ color: 'var(--text-muted)' }}>
              Unlock your portable vault to access saved server credentials.
            </p>
            <button
              type="button"
              onClick={onUnlockVault}
              className="w-full h-7 rounded text-[12px] font-medium text-white cursor-pointer"
              style={{ backgroundColor: 'var(--accent)' }}
            >
              Unlock Vault
            </button>
          </div>
        ) : grouped.length === 0 ? (
          <div className="px-3 py-8 text-center space-y-2">
            <Server size={20} className="mx-auto opacity-40" style={{ color: 'var(--text-muted)' }} />
            <div className="text-[12px]" style={{ color: 'var(--text-muted)' }}>
              {query ? 'No matching servers' : 'No saved sites yet'}
            </div>
            {!query && (
              <button
                type="button"
                onClick={onNewSite}
                className="text-[11px] font-medium hover:underline cursor-pointer"
                style={{ color: 'var(--accent)' }}
              >
                + Create your first site
              </button>
            )}
          </div>
        ) : (
          grouped.map(([groupName, items]) => {
            const isCollapsed = !!collapsedGroups[groupName];
            return (
              <div key={groupName}>
                <button
                  type="button"
                  onClick={() => toggleGroup(groupName)}
                  className="w-full flex items-center gap-1 px-1.5 py-1 text-[11px] font-semibold uppercase tracking-wider rounded hover:bg-black/5 dark:hover:bg-white/5"
                  style={{ color: 'var(--text-muted)' }}
                >
                  {isCollapsed ? <ChevronRight size={12} /> : <ChevronDown size={12} />}
                  <span className="truncate">{groupName}</span>
                  <span className="ml-auto font-mono-code text-[10px]">{items.length}</span>
                </button>

                {!isCollapsed && (
                  <div className="mt-0.5 space-y-0.5">
                    {items.map((site) => {
                      const isActive = site.id === activeSiteId;
                      return (
                        <div
                          key={site.id}
                          onClick={() => onConnectSite(site)}
                          title="Click to switch to active tab or connect"
                          className="group flex items-center gap-2 px-2 py-1.5 rounded border cursor-pointer transition-colors"
                          style={{
                            backgroundColor: isActive ? 'var(--bg-active)' : 'transparent',
                            borderColor: isActive ? 'var(--accent)' : 'transparent',
                          }}
                        >
                          <span
                            className="w-2 h-2 rounded-full shrink-0"
                            style={{ backgroundColor: site.color || 'var(--accent)' }}
                          />
                          <div className="min-w-0 flex-1">
                            <div className="flex items-center gap-1.5">
                              <span className="text-[12px] font-medium truncate" style={{ color: 'var(--text-primary)' }}>
                                {site.name}
                              </span>
                              <span
                                className="font-mono-code text-[9px] px-1 rounded shrink-0"
                                style={{
                                  backgroundColor: 'var(--bg-surface)',
                                  color: 'var(--text-muted)',
                                  border: '1px solid var(--border-subtle)',
                                }}
                              >
                                {protocolShortLabel(site.protocol)}
                              </span>
                            </div>
                            <div className="text-[11px] font-mono-code truncate" style={{ color: 'var(--text-muted)' }}>
                              {site.username ? `${site.username}@` : ''}
                              {site.host}:{site.port}
                            </div>
                          </div>

                          <div
                            className="hidden group-hover:flex items-center gap-0.5 shrink-0"
                            onClick={(e) => e.stopPropagation()}
                          >
                            <button
                              type="button"
                              onClick={() => onConnectSiteNewTab(site)}
                              title="Open in New Tab"
                              className="p-1 rounded hover:bg-black/10 dark:hover:bg-white/10"
                              style={{ color: 'var(--accent)' }}
                            >
                              <Plus size={11} />
                            </button>
                            <button
                              type="button"
                              onClick={() => onEditSite(site)}
                              title="Edit Site"
                              className="p-1 rounded hover:bg-black/10 dark:hover:bg-white/10"
                              style={{ color: 'var(--text-secondary)' }}
                            >
                              <Pencil size={11} />
                            </button>
                            <button
                              type="button"
                              onClick={() => onDeleteSite(site)}
                              title="Delete Site"
                              className="p-1 rounded hover:bg-red-500/15"
                              style={{ color: 'var(--danger)' }}
                            >
                              <Trash2 size={11} />
                            </button>
                          </div>
                        </div>
                      );
                    })}
                  </div>
                )}
              </div>
            );
          })
        )}
      </div>

      {/* Portable Vault Footer */}
      {vaultStatus && (
        <div
          className="h-7 px-2.5 border-t flex items-center justify-between text-[11px] shrink-0"
          style={{
            borderColor: 'var(--border-subtle)',
            color: 'var(--text-muted)',
          }}
          title={vaultStatus.dataDir}
        >
          <span className="flex items-center gap-1 truncate">
            {vaultStatus.masterPasswordEnabled ? <Lock size={11} /> : <LockOpen size={11} />}
            <span className="truncate">{vaultStatus.isPortable ? 'Portable Vault' : 'Local Vault'}</span>
          </span>
          {vaultStatus.masterPasswordEnabled && !vaultStatus.locked && (
            <button
              type="button"
              onClick={onLockVault}
              className="hover:underline text-[10px] font-medium cursor-pointer"
              style={{ color: 'var(--accent)' }}
            >
              Lock
            </button>
          )}
        </div>
      )}
    </aside>
  );
};
