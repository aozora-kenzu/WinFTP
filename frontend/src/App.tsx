import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { TerminalSquare, Download, X } from 'lucide-react';
import { EventsOn, OnFileDrop, OnFileDropOff } from '../wailsjs/runtime/runtime';
import * as AppAPI from '../wailsjs/go/main/App';
import { localfs, main, protocol, session, storage, transfer, updater } from '../wailsjs/go/models';
import {
  ConflictRequest,
  EditorTarget,
  HostKeyVerifyRequest,
  LogEntry,
  ToastItem,
  UpdateProgressEvent,
} from './types';
import { computeDirectoryCompare } from './utils/compare';
import { dirnamePosix, dirnameWin, joinPosix, joinWin } from './utils/format';
import { TitleBar } from './components/TitleBar';
import { QuickConnectBar } from './components/QuickConnectBar';
import { SiteSidebar } from './components/SiteSidebar';
import { FilePane, InternalDragPayload } from './components/FilePane';
import { BottomDrawer } from './components/BottomDrawer';
import { SSHTerminal } from './components/SSHTerminal';
import { QuickEditorModal } from './components/QuickEditorModal';
import { CommandPalette } from './components/CommandPalette';
import { SiteEditorModal } from './components/SiteEditorModal';
import { ChmodModal } from './components/ChmodModal';
import { PropertiesModal } from './components/PropertiesModal';
import { ConflictModal } from './components/ConflictModal';
import { HostKeyModal } from './components/HostKeyModal';
import { VaultUnlockModal } from './components/VaultUnlockModal';
import { SettingsModal } from './components/SettingsModal';
import { AboutModal } from './components/AboutModal';
import { ToastContainer } from './components/ToastContainer';

export function App() {
  const [tabs, setTabs] = useState<session.SessionInfo[]>([]);
  const [activeTabId, setActiveTabId] = useState<string>('');
  const [sites, setSites] = useState<storage.SiteProfile[]>([]);
  const [vaultStatus, setVaultStatus] = useState<storage.VaultStatus | null>(null);
  const [settings, setSettings] = useState<storage.AppSettings | null>(null);
  const [knownHosts, setKnownHosts] = useState<storage.KnownHostEntry[]>([]);
  const [drives, setDrives] = useState<localfs.DriveInfo[]>([]);

  const [sidebarOpen, setSidebarOpen] = useState(true);
  const [layoutMode, setLayoutMode] = useState<'dual' | 'remote'>('dual');
  const [compareActive, setCompareActive] = useState(false);
  const [isMaximized, setIsMaximized] = useState(false);
  const [resolvedTheme, setResolvedTheme] = useState<'light' | 'dark'>('light');
  const [activePane, setActivePane] = useState<'local' | 'remote'>('remote');
  const [internalDrag, setInternalDrag] = useState<InternalDragPayload | null>(null);

  // Directory listings keyed by tab ID
  const [localPaths, setLocalPaths] = useState<Record<string, string>>({});
  const [localEntriesMap, setLocalEntriesMap] = useState<Record<string, protocol.FileEntry[]>>({});
  const [localLoading, setLocalLoading] = useState(false);
  const [localSelected, setLocalSelected] = useState<string[]>([]);

  const [remoteEntriesMap, setRemoteEntriesMap] = useState<Record<string, protocol.FileEntry[]>>({});
  const [remoteLoading, setRemoteLoading] = useState(false);
  const [remoteSelected, setRemoteSelected] = useState<string[]>([]);
  const [connecting, setConnecting] = useState(false);

  // Transfers & Logs
  const [drawerOpen, setDrawerOpen] = useState(false);
  const [drawerTab, setDrawerTab] = useState<'transfers' | 'logs' | 'terminal'>('transfers');
  const [drawerHeight, setDrawerHeight] = useState(210);
  const [jobs, setJobs] = useState<transfer.TransferJob[]>([]);
  const [logs, setLogs] = useState<LogEntry[]>([]);

  // Modals
  const [commandOpen, setCommandOpen] = useState(false);
  const [settingsOpen, setSettingsOpen] = useState(false);
  const [aboutOpen, setAboutOpen] = useState(false);
  const [appInfo, setAppInfo] = useState<updater.AppInfo | null>(null);
  const [updateResult, setUpdateResult] = useState<updater.UpdateCheckResult | null>(null);
  const [updateProgress, setUpdateProgress] = useState<UpdateProgressEvent | null>(null);
  const [checkingUpdate, setCheckingUpdate] = useState(false);
  const [applyingUpdate, setApplyingUpdate] = useState(false);
  const [bannerDismissed, setBannerDismissed] = useState(false);
  const [vaultPromptOpen, setVaultPromptOpen] = useState(false);
  const [siteModalDraft, setSiteModalDraft] = useState<Partial<storage.SiteProfile> | null>(null);
  const [chmodTarget, setChmodTarget] = useState<protocol.FileEntry | null>(null);
  const [propsTarget, setPropsTarget] = useState<{ entry: protocol.FileEntry; kind: 'local' | 'remote' } | null>(null);
  const [editorState, setEditorState] = useState<{ target: EditorTarget; content: string } | null>(null);
  const [deleteConfirm, setDeleteConfirm] = useState<{
    kind: 'local' | 'remote';
    entries: protocol.FileEntry[];
  } | null>(null);

  const [conflictQueue, setConflictQueue] = useState<ConflictRequest[]>([]);
  const [hostKeyQueue, setHostKeyQueue] = useState<HostKeyVerifyRequest[]>([]);
  const [toasts, setToasts] = useState<ToastItem[]>([]);

  const pushToast = useCallback((type: ToastItem['type'], message: string) => {
    const id = `${Date.now()}-${Math.random().toString(36).slice(2, 7)}`;
    setToasts((prev) => [...prev.slice(-4), { id, type, message }]);
    setTimeout(() => {
      setToasts((prev) => prev.filter((t) => t.id !== id));
    }, 4200);
  }, []);

  const activeSession = useMemo(
    () => tabs.find((t) => t.id === activeTabId),
    [tabs, activeTabId],
  );

  const currentLocalCwd = useMemo(
    () => localPaths[activeTabId] || activeSession?.localCwd || 'C:\\',
    [localPaths, activeTabId, activeSession],
  );

  const currentLocalEntries = useMemo(
    () => localEntriesMap[activeTabId] || [],
    [localEntriesMap, activeTabId],
  );

  const currentRemoteEntries = useMemo(
    () => remoteEntriesMap[activeTabId] || [],
    [remoteEntriesMap, activeTabId],
  );

  const compareMaps = useMemo(() => {
    if (!compareActive || !activeSession?.connected) return null;
    return computeDirectoryCompare(currentLocalEntries, currentRemoteEntries);
  }, [compareActive, activeSession?.connected, currentLocalEntries, currentRemoteEntries]);

  // Keep refs for event listeners
  const tabsRef = useRef(tabs);
  tabsRef.current = tabs;
  const localEntriesMapRef = useRef(localEntriesMap);
  localEntriesMapRef.current = localEntriesMap;
  const activeTabIdRef = useRef(activeTabId);
  activeTabIdRef.current = activeTabId;
  const activeSessionRef = useRef(activeSession);
  activeSessionRef.current = activeSession;
  const currentLocalCwdRef = useRef(currentLocalCwd);
  currentLocalCwdRef.current = currentLocalCwd;
  const connectingRef = useRef(connecting);
  connectingRef.current = connecting;

  // Theme resolution (Paper Light / Obsidian Dark)
  useEffect(() => {
    const applyTheme = () => {
      const mode = settings?.theme || 'system';
      let next: 'light' | 'dark' = 'light';
      if (mode === 'light' || mode === 'dark') {
        next = mode;
      } else {
        const dark = window.matchMedia('(prefers-color-scheme: dark)').matches;
        next = dark ? 'dark' : 'light';
      }
      document.documentElement.dataset.theme = next;
      setResolvedTheme(next);
    };
    applyTheme();
    const mq = window.matchMedia('(prefers-color-scheme: dark)');
    mq.addEventListener('change', applyTheme);
    return () => mq.removeEventListener('change', applyTheme);
  }, [settings?.theme]);

  const loadLocalDir = useCallback(
    async (tabId: string, dirPath: string) => {
      if (!tabId || !dirPath) return;
      setLocalLoading(true);
      try {
        const entries = await AppAPI.LocalList(dirPath);
        setLocalPaths((prev) => ({ ...prev, [tabId]: dirPath }));
        setLocalEntriesMap((prev) => ({ ...prev, [tabId]: entries || [] }));
        setLocalSelected([]);
      } catch (err) {
        pushToast('error', `Local browse failed: ${err}`);
      } finally {
        setLocalLoading(false);
      }
    },
    [pushToast],
  );

  const loadRemoteDir = useCallback(
    async (tabId: string, remotePath: string) => {
      if (!tabId) return;
      setRemoteLoading(true);
      try {
        const entries = await AppAPI.RemoteList(tabId, remotePath);
        setRemoteEntriesMap((prev) => ({ ...prev, [tabId]: entries || [] }));
        setTabs((prev) =>
          prev.map((t) => (t.id === tabId ? { ...t, remoteCwd: remotePath } : t)),
        );
        setRemoteSelected([]);
      } catch (err) {
        pushToast('error', `Remote browse failed: ${err}`);
      } finally {
        setRemoteLoading(false);
      }
    },
    [pushToast],
  );

  const refreshVaultAndSites = useCallback(async () => {
    const st = await AppAPI.GetVaultStatus();
    setVaultStatus(st);
    if (st.locked) {
      setSites([]);
      setVaultPromptOpen(true);
    } else {
      const list = await AppAPI.ListSites();
      setSites(list || []);
    }
  }, []);

  const runUpdateCheck = useCallback(
    async (notifyIfAvailable: boolean) => {
      setCheckingUpdate(true);
      try {
        const res = await AppAPI.CheckForUpdate();
        setUpdateResult(res);
        if (res.updateAvailable) {
          setBannerDismissed(false);
          if (notifyIfAvailable) {
            pushToast('info', `WinFTP ${res.latestVersion} is available!`);
          }
        }
      } catch (err) {
        if (notifyIfAvailable) {
          pushToast('error', `Update check failed: ${err}`);
        }
      } finally {
        setCheckingUpdate(false);
      }
    },
    [pushToast],
  );

  const handleApplyUpdate = useCallback(async () => {
    if (!updateResult?.assetUrl || applyingUpdate) return;
    setApplyingUpdate(true);
    try {
      await AppAPI.DownloadAndApplyUpdate(updateResult.assetUrl, updateResult.assetName);
    } catch (err) {
      setApplyingUpdate(false);
      pushToast('error', `Update failed: ${err}`);
    }
  }, [updateResult, applyingUpdate, pushToast]);

  // Initial bootstrap
  useEffect(() => {
    let updateTimer: number | undefined;
    const boot = async () => {
      try {
        const [cfg, tabList, driveList, khList, txList, maxState, info] = await Promise.all([
          AppAPI.GetSettings(),
          AppAPI.ListTabs(),
          AppAPI.LocalDrives(),
          AppAPI.ListKnownHosts(),
          AppAPI.ListTransfers(),
          AppAPI.WindowIsMaximized(),
          AppAPI.GetAppInfo(),
        ]);
        setSettings(cfg);
        setAppInfo(info);
        setLayoutMode(cfg.defaultLayout === 'remote' ? 'remote' : 'dual');
        setDrives(driveList || []);
        setKnownHosts(khList || []);
        setJobs(txList || []);
        setIsMaximized(maxState);

        let initialTabs = tabList || [];
        if (initialTabs.length === 0) {
          const home = await AppAPI.LocalHomeDir();
          const first = await AppAPI.CreateTab(home);
          initialTabs = [first];
        }
        setTabs(initialTabs);
        const firstTab = initialTabs[0];
        setActiveTabId(firstTab.id);
        await loadLocalDir(firstTab.id, firstTab.localCwd);
        await refreshVaultAndSites();

        if (cfg.autoCheckUpdates !== false) {
          updateTimer = window.setTimeout(() => {
            void runUpdateCheck(true);
          }, 2000);
        }
      } catch (err) {
        pushToast('error', `Startup failed: ${err}`);
      }
    };
    void boot();
    return () => {
      if (updateTimer) window.clearTimeout(updateTimer);
    };
  }, [loadLocalDir, refreshVaultAndSites, runUpdateCheck, pushToast]);

  // Wails real-time event listeners + Windows Explorer File Drop
  useEffect(() => {
    const offTx = EventsOn('transfer:update', (list: transfer.TransferJob[]) => {
      setJobs(list || []);
    });
    const offConflict = EventsOn('transfer:conflict', (req: ConflictRequest) => {
      setConflictQueue((prev) => [...prev, req]);
    });
    const offHostKey = EventsOn('hostkey:verify', (req: HostKeyVerifyRequest) => {
      setHostKeyQueue((prev) => [...prev, req]);
    });
    const offLog = EventsOn('app:log', (entry: LogEntry) => {
      setLogs((prev) => [...prev.slice(-399), entry]);
    });
    const offRefresh = EventsOn('session:refresh', (sid: string) => {
      if (sid === activeTabIdRef.current) {
        const sess = activeSessionRef.current;
        if (sess?.connected) {
          void loadRemoteDir(sid, sess.remoteCwd || '/');
        }
        void loadLocalDir(sid, currentLocalCwdRef.current);
      }
    });
    const offUpdater = EventsOn('updater:progress', (ev: UpdateProgressEvent) => {
      setUpdateProgress(ev);
    });

    OnFileDrop(async (_x, _y, paths) => {
      if (!paths || paths.length === 0) return;
      const sess = activeSessionRef.current;
      if (!sess?.connected) {
        pushToast('warning', 'Connect to a remote server first to upload files.');
        return;
      }
      try {
        const count = await AppAPI.EnqueueUploads(sess.id, paths, sess.remoteCwd || '/');
        if (count > 0) {
          setDrawerOpen(true);
          setDrawerTab('transfers');
          pushToast('info', `Queued ${count} upload(s) from Explorer`);
        }
      } catch (err) {
        pushToast('error', `Drop upload failed: ${err}`);
      }
    }, true);

    return () => {
      offTx();
      offConflict();
      offHostKey();
      offLog();
      offRefresh();
      offUpdater();
      OnFileDropOff();
    };
  }, [loadLocalDir, loadRemoteDir, pushToast]);

  // Tab & Connection actions
  const handleNewTab = useCallback(async () => {
    const home = currentLocalCwd || (await AppAPI.LocalHomeDir());
    const tab = await AppAPI.CreateTab(home);
    setTabs((prev) => [...prev, tab]);
    setActiveTabId(tab.id);
    await loadLocalDir(tab.id, tab.localCwd);
  }, [currentLocalCwd, loadLocalDir]);

  const handleCloseTab = useCallback(
    async (tabId: string) => {
      if (tabs.length <= 1) return;
      await AppAPI.CloseTab(tabId);
      setTabs((prev) => {
        const next = prev.filter((t) => t.id !== tabId);
        if (activeTabId === tabId && next.length > 0) {
          setActiveTabId(next[0].id);
        }
        return next;
      });
    },
    [tabs.length, activeTabId],
  );

  const handleConnect = useCallback(
    async (req: main.ConnectRequest, overrideLocalDir?: string, explicitTabId?: string) => {
      const targetTabId = explicitTabId || activeTabIdRef.current;
      if (!targetTabId) return;
      setConnecting(true);
      try {
        const updated = await AppAPI.ConnectTab(targetTabId, req);
        setTabs((prev) => prev.map((t) => (t.id === targetTabId ? updated : t)));
        if (updated.protocol !== 'ssh') {
          await loadRemoteDir(targetTabId, updated.remoteCwd || '/');
        }
        if (overrideLocalDir) {
          await loadLocalDir(targetTabId, overrideLocalDir);
        }
        pushToast('success', `Connected to ${updated.host}`);
      } catch (err) {
        pushToast('error', `Connection failed: ${err}`);
      } finally {
        setConnecting(false);
      }
    },
    [loadLocalDir, loadRemoteDir, pushToast],
  );

  const handleConnectSite = useCallback(
    async (site: storage.SiteProfile, forceNewTab = false) => {
      if (connectingRef.current) return;

      if (!forceNewTab) {
        const existing = tabsRef.current.find(
          (t) =>
            t.connected &&
            (t.siteId === site.id ||
              (t.protocol === site.protocol &&
                t.host === site.host &&
                t.port === site.port &&
                t.username === site.username)),
        );
        if (existing) {
          setActiveTabId(existing.id);
          activeTabIdRef.current = existing.id;
          if (!localEntriesMapRef.current[existing.id]) {
            await loadLocalDir(existing.id, existing.localCwd);
          }
          return;
        }
      }

      let targetTabId = activeTabIdRef.current;
      if (forceNewTab || activeSessionRef.current?.connected) {
        const initialLocal = site.localPath || currentLocalCwdRef.current || (await AppAPI.LocalHomeDir());
        const newTab = await AppAPI.CreateTab(initialLocal);
        setTabs((prev) => [...prev, newTab]);
        setActiveTabId(newTab.id);
        activeTabIdRef.current = newTab.id;
        targetTabId = newTab.id;
        await loadLocalDir(newTab.id, newTab.localCwd);
      }

      const req = main.ConnectRequest.createFrom({
        siteId: site.id,
        name: site.name,
        color: site.color,
        protocol: site.protocol,
        host: site.host,
        port: site.port,
        username: site.username,
        password: site.password,
        authType: site.authType,
        privateKeyPath: site.privateKeyPath,
        passphrase: site.passphrase,
        remotePath: site.remotePath,
        allowInsecureTls: site.allowInsecureTls,
        passiveMode: site.passiveMode,
        timeoutSec: site.timeoutSec,
      });
      await handleConnect(req, site.localPath || undefined, targetTabId);
    },
    [handleConnect, loadLocalDir],
  );

  const handleDisconnect = useCallback(async () => {
    if (!activeTabId) return;
    await AppAPI.DisconnectTab(activeTabId);
    setTabs((prev) =>
      prev.map((t) => (t.id === activeTabId ? { ...t, connected: false } : t)),
    );
    setRemoteEntriesMap((prev) => ({ ...prev, [activeTabId]: [] }));
    pushToast('info', 'Disconnected');
  }, [activeTabId, pushToast]);

  const handleCycleTheme = useCallback(async () => {
    if (!settings) return;
    const order = ['system', 'light', 'dark'];
    const next = order[(order.indexOf(settings.theme) + 1) % order.length];
    const saved = await AppAPI.SaveSettings({ ...settings, theme: next });
    setSettings(saved);
  }, [settings]);

  const handleRefreshActive = useCallback(() => {
    if (!activeTabId) return;
    if (activePane === 'local') {
      void loadLocalDir(activeTabId, currentLocalCwd);
    } else if (activeSession?.connected) {
      void loadRemoteDir(activeTabId, activeSession.remoteCwd || '/');
    }
  }, [activeTabId, activePane, activeSession, currentLocalCwd, loadLocalDir, loadRemoteDir]);

  const canOpenDrawerTerminal = !!(activeSession?.connected && activeSession.protocol === 'sftp');

  const handleToggleDrawerTerminal = useCallback(() => {
    if (!activeSessionRef.current?.connected || activeSessionRef.current.protocol !== 'sftp') return;
    setDrawerOpen((wasOpen) => {
      if (wasOpen && drawerTab === 'terminal') {
        return false;
      }
      setDrawerTab('terminal');
      return true;
    });
  }, [drawerTab]);

  // Global keyboard shortcuts
  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'k') {
        e.preventDefault();
        setCommandOpen((o) => !o);
      } else if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 't') {
        e.preventDefault();
        void handleNewTab();
      } else if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'w') {
        e.preventDefault();
        void handleCloseTab(activeTabId);
      } else if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'b') {
        e.preventDefault();
        setSidebarOpen((o) => !o);
      } else if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'j') {
        e.preventDefault();
        setDrawerOpen((o) => !o);
      } else if ((e.ctrlKey || e.metaKey) && e.key === '`') {
        e.preventDefault();
        handleToggleDrawerTerminal();
      } else if ((e.ctrlKey || e.metaKey) && e.shiftKey && e.key.toLowerCase() === 'd') {
        e.preventDefault();
        setLayoutMode((m) => (m === 'dual' ? 'remote' : 'dual'));
      } else if ((e.ctrlKey || e.metaKey) && e.shiftKey && e.key.toLowerCase() === 'c') {
        e.preventDefault();
        setCompareActive((c) => !c);
      }
    };
    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  }, [activeTabId, handleCloseTab, handleNewTab, handleToggleDrawerTerminal]);

  // File operations
  const handleUploadEntries = async (entries: protocol.FileEntry[]) => {
    if (!activeSession?.connected) {
      pushToast('warning', 'Connect to a remote server first to upload files.');
      return;
    }
    try {
      const count = await AppAPI.EnqueueUploads(
        activeSession.id,
        entries.map((e) => e.path),
        activeSession.remoteCwd || '/',
      );
      if (count > 0) {
        setDrawerOpen(true);
        setDrawerTab('transfers');
        pushToast('info', `Queued ${count} upload(s)`);
      }
    } catch (err) {
      pushToast('error', `Upload failed: ${err}`);
    }
  };

  const handleDownloadEntries = async (entries: protocol.FileEntry[]) => {
    if (!activeSession?.connected) return;
    try {
      const count = await AppAPI.EnqueueDownloads(
        activeSession.id,
        entries.map((e) => e.path),
        currentLocalCwd,
      );
      if (count > 0) {
        setDrawerOpen(true);
        setDrawerTab('transfers');
        pushToast('info', `Queued ${count} download(s)`);
      }
    } catch (err) {
      pushToast('error', `Download failed: ${err}`);
    }
  };

  const performDelete = async (kind: 'local' | 'remote', entries: protocol.FileEntry[]) => {
    try {
      if (kind === 'local') {
        await AppAPI.LocalDelete(entries.map((e) => e.path));
        await loadLocalDir(activeTabId, currentLocalCwd);
      } else if (activeSession) {
        await AppAPI.RemoteDelete(
          activeSession.id,
          entries.map((e) => main.DeleteRemoteItem.createFrom({ path: e.path, isDir: e.isDir })),
        );
        await loadRemoteDir(activeSession.id, activeSession.remoteCwd || '/');
      }
      pushToast('success', `Deleted ${entries.length} item(s)`);
    } catch (err) {
      pushToast('error', `Delete failed: ${err}`);
    }
  };

  const handleRequestDelete = async (kind: 'local' | 'remote', entries: protocol.FileEntry[]) => {
    if (entries.length === 0) return;
    if (settings?.confirmDelete !== false) {
      setDeleteConfirm({ kind, entries });
    } else {
      await performDelete(kind, entries);
    }
  };

  const handleOpenEditor = async (kind: 'local' | 'remote', entry: protocol.FileEntry) => {
    try {
      const content =
        kind === 'remote'
          ? await AppAPI.RemoteReadText(activeTabId, entry.path)
          : await AppAPI.LocalReadText(entry.path);
      setEditorState({
        target: {
          mode: kind,
          sessionId: kind === 'remote' ? activeTabId : undefined,
          path: entry.path,
          name: entry.name,
          size: entry.size,
        },
        content,
      });
    } catch (err) {
      pushToast('error', `Cannot open file: ${err}`);
    }
  };

  const selectionSummary = useMemo(() => {
    const activeSel = activePane === 'local' ? localSelected : remoteSelected;
    if (activeSel.length === 0) return '';
    return `${activeSel.length} selected (${activePane})`;
  }, [activePane, localSelected, remoteSelected]);

  return (
    <div
      className="h-screen w-screen flex flex-col overflow-hidden border"
      style={{
        backgroundColor: 'var(--bg-canvas)',
        borderColor: 'var(--border-subtle)',
        color: 'var(--text-primary)',
      }}
    >
      <TitleBar
        tabs={tabs}
        activeTabId={activeTabId}
        sidebarOpen={sidebarOpen}
        layoutMode={layoutMode}
        compareActive={compareActive}
        canOpenTerminal={canOpenDrawerTerminal}
        terminalActive={drawerOpen && drawerTab === 'terminal'}
        updateAvailable={!!updateResult?.updateAvailable}
        themeSetting={(settings?.theme as 'system' | 'light' | 'dark') || 'system'}
        isMaximized={isMaximized}
        onSelectTab={async (id) => {
          setActiveTabId(id);
          const tab = tabs.find((t) => t.id === id);
          if (tab && !localEntriesMap[id]) {
            await loadLocalDir(id, tab.localCwd);
          }
        }}
        onNewTab={handleNewTab}
        onCloseTab={handleCloseTab}
        onToggleSidebar={() => setSidebarOpen((o) => !o)}
        onToggleLayout={() => setLayoutMode((m) => (m === 'dual' ? 'remote' : 'dual'))}
        onToggleCompare={() => setCompareActive((c) => !c)}
        onOpenTerminal={handleToggleDrawerTerminal}
        onCycleTheme={handleCycleTheme}
        onOpenCommandPalette={() => setCommandOpen(true)}
        onOpenAbout={() => setAboutOpen(true)}
        onOpenSettings={() => setSettingsOpen(true)}
        onMinimize={() => AppAPI.WindowMinimize()}
        onToggleMaximize={async () => {
          await AppAPI.WindowToggleMaximize();
          setIsMaximized(await AppAPI.WindowIsMaximized());
        }}
        onClose={() => AppAPI.WindowClose()}
      />

      <QuickConnectBar
        activeSession={activeSession}
        connecting={connecting}
        onConnect={(req) => handleConnect(req)}
        onDisconnect={handleDisconnect}
        onSaveAsSite={(draft) =>
          setSiteModalDraft({
            name: draft.host || 'New Server',
            protocol: draft.protocol,
            host: draft.host,
            port: draft.port,
            username: draft.username,
            password: draft.password,
            authType: draft.authType,
            privateKeyPath: draft.privateKeyPath,
          })
        }
        onPickKeyFile={() => AppAPI.PickPrivateKeyFile()}
      />

      {updateResult?.updateAvailable && !bannerDismissed && (
        <div
          className="h-8 px-3 border-b flex items-center justify-between text-[12px] shrink-0"
          style={{
            backgroundColor: 'var(--accent-subtle)',
            borderColor: 'var(--border-subtle)',
            color: 'var(--text-primary)',
          }}
        >
          <div className="flex items-center gap-2 min-w-0">
            <Download size={13} style={{ color: 'var(--accent)' }} />
            <span className="font-medium truncate">
              {applyingUpdate && updateProgress
                ? `${updateProgress.message} (${updateProgress.percent}%)`
                : `WinFTP ${updateResult.latestVersion} is available (current: ${updateResult.currentVersion})`}
            </span>
          </div>
          <div className="flex items-center gap-2 shrink-0">
            {updateResult.assetUrl ? (
              <button
                type="button"
                disabled={applyingUpdate}
                onClick={handleApplyUpdate}
                className="h-6 px-2.5 rounded text-[11px] font-medium text-white cursor-pointer disabled:opacity-60"
                style={{ backgroundColor: 'var(--accent)' }}
              >
                {applyingUpdate ? 'Updating...' : 'Update & Restart'}
              </button>
            ) : (
              <button
                type="button"
                onClick={() => AppAPI.OpenExternalURL(updateResult.releaseUrl)}
                className="h-6 px-2.5 rounded text-[11px] font-medium text-white cursor-pointer"
                style={{ backgroundColor: 'var(--accent)' }}
              >
                Open Release
              </button>
            )}
            <button
              type="button"
              onClick={() => setAboutOpen(true)}
              className="h-6 px-2 rounded border text-[11px] cursor-pointer"
              style={{ backgroundColor: 'var(--bg-surface)', borderColor: 'var(--border-subtle)' }}
            >
              Details
            </button>
            <button
              type="button"
              onClick={() => setBannerDismissed(true)}
              title="Dismiss"
              className="p-1 rounded hover:bg-black/10 dark:hover:bg-white/10"
              style={{ color: 'var(--text-secondary)' }}
            >
              <X size={12} />
            </button>
          </div>
        </div>
      )}

      {/* Main Workspace */}
      <div className="flex-1 flex min-h-0 overflow-hidden">
        {sidebarOpen && (
          <SiteSidebar
            sites={sites}
            vaultStatus={vaultStatus}
            activeSiteId={activeSession?.siteId}
            onConnectSite={(site) => handleConnectSite(site, false)}
            onConnectSiteNewTab={(site) => handleConnectSite(site, true)}
            onNewSite={() => setSiteModalDraft({ protocol: 'sftp', port: 22, passiveMode: true })}
            onEditSite={(site) => setSiteModalDraft(site)}
            onDeleteSite={async (site) => {
              await AppAPI.DeleteSite(site.id);
              await refreshVaultAndSites();
              pushToast('info', `Deleted site "${site.name}"`);
            }}
            onImportSites={async () => {
              try {
                const n = await AppAPI.ImportSites();
                if (n > 0) {
                  await refreshVaultAndSites();
                  pushToast('success', `Imported ${n} server profile(s)`);
                }
              } catch (err) {
                pushToast('error', `Import failed: ${err}`);
              }
            }}
            onExportSites={async () => {
              try {
                const out = await AppAPI.ExportSites(true);
                if (out) pushToast('success', `Exported sites to ${out}`);
              } catch (err) {
                pushToast('error', `Export failed: ${err}`);
              }
            }}
            onLockVault={async () => {
              await AppAPI.LockVault();
              await refreshVaultAndSites();
            }}
            onUnlockVault={() => setVaultPromptOpen(true)}
          />
        )}

        {/* Dual-Pane, Remote-Only, or Full-Tab SSH Terminal */}
        <main className="flex-1 flex min-w-0 min-h-0 overflow-hidden relative">
          {tabs
            .filter((t) => t.protocol === 'ssh' && t.connected)
            .map((t) => {
              const isCurrent = t.id === activeTabId;
              return (
                <div key={`ssh-${t.id}`} className={isCurrent ? 'flex-1 flex min-w-0 min-h-0' : 'hidden'}>
                  <SSHTerminal
                    sessionId={t.id}
                    connected={t.connected}
                    visible={isCurrent}
                    resolvedTheme={resolvedTheme}
                    initialDir={t.remoteCwd}
                    hostLabel={`${t.username ? `${t.username}@` : ''}${t.host}:${t.port}`}
                    mode="full"
                  />
                </div>
              );
            })}

          {activeSession?.protocol === 'ssh' && !activeSession.connected ? (
            <div className="flex-1 flex flex-col items-center justify-center p-6 text-center bg-tech-grid">
              <div
                className="max-w-xs p-5 rounded-lg border space-y-2"
                style={{
                  backgroundColor: 'var(--bg-surface)',
                  borderColor: 'var(--border-subtle)',
                }}
              >
                <TerminalSquare size={24} className="mx-auto" style={{ color: 'var(--accent)' }} />
                <div className="text-[13px] font-semibold">SSH Terminal — Disconnected</div>
                <p className="text-[12px]" style={{ color: 'var(--text-muted)' }}>
                  Click Connect above to re-establish the SSH shell session.
                </p>
              </div>
            </div>
          ) : activeSession?.protocol === 'ssh' && activeSession.connected ? null : (
            <>
              {layoutMode === 'dual' && (
            <>
              <FilePane
                kind="local"
                title="Local"
                cwd={currentLocalCwd}
                entries={currentLocalEntries}
                loading={localLoading}
                connected={true}
                drives={drives}
                selectedPaths={localSelected}
                compareActive={compareActive}
                compareMap={compareMaps?.local}
                isActivePane={activePane === 'local'}
                internalDrag={internalDrag}
                onInternalDragStart={setInternalDrag}
                onInternalDragEnd={() => setInternalDrag(null)}
                onFocusPane={() => setActivePane('local')}
                onSelectPaths={setLocalSelected}
                onNavigate={(p) => loadLocalDir(activeTabId, p)}
                onUp={() => loadLocalDir(activeTabId, dirnameWin(currentLocalCwd))}
                onRefresh={() => loadLocalDir(activeTabId, currentLocalCwd)}
                onSelectDrive={(d) => loadLocalDir(activeTabId, d)}
                onCreateFolder={async (name) => {
                  await AppAPI.LocalMkdir(joinWin(currentLocalCwd, name));
                  await loadLocalDir(activeTabId, currentLocalCwd);
                }}
                onCreateFile={async (name) => {
                  await AppAPI.LocalCreateFile(joinWin(currentLocalCwd, name));
                  await loadLocalDir(activeTabId, currentLocalCwd);
                }}
                onRename={async (entry, newName) => {
                  await AppAPI.LocalRename(entry.path, joinWin(dirnameWin(entry.path), newName));
                  await loadLocalDir(activeTabId, currentLocalCwd);
                }}
                onDelete={(entries) => handleRequestDelete('local', entries)}
                onTransferPrimary={handleUploadEntries}
                onEditFile={(entry) => handleOpenEditor('local', entry)}
                onProperties={(entry) => setPropsTarget({ entry, kind: 'local' })}
                onRevealLocal={(entry) => AppAPI.LocalReveal(entry.path)}
                onDropFromOtherPane={async (srcKind, paths) => {
                  if (srcKind === 'remote' && activeSession?.connected) {
                    const count = await AppAPI.EnqueueDownloads(activeSession.id, paths, currentLocalCwd);
                    if (count > 0) {
                      setDrawerOpen(true);
                      setDrawerTab('transfers');
                      pushToast('info', `Queued ${count} download(s)`);
                    }
                  }
                }}
                onCopyPath={(p) => {
                  void navigator.clipboard.writeText(p);
                  pushToast('info', 'Copied local path');
                }}
              />
              <div className="w-px shrink-0" style={{ backgroundColor: 'var(--border-subtle)' }} />
            </>
          )}

          <FilePane
            kind="remote"
            title={activeSession?.connected ? activeSession.label || activeSession.host : 'Remote'}
            cwd={activeSession?.remoteCwd || '/'}
            entries={currentRemoteEntries}
            loading={remoteLoading}
            connected={!!activeSession?.connected}
            selectedPaths={remoteSelected}
            compareActive={compareActive}
            compareMap={compareMaps?.remote}
            isActivePane={activePane === 'remote'}
            internalDrag={internalDrag}
            onInternalDragStart={setInternalDrag}
            onInternalDragEnd={() => setInternalDrag(null)}
            onFocusPane={() => setActivePane('remote')}
            onSelectPaths={setRemoteSelected}
            onNavigate={(p) => loadRemoteDir(activeTabId, p)}
            onUp={() => loadRemoteDir(activeTabId, dirnamePosix(activeSession?.remoteCwd || '/'))}
            onRefresh={() => loadRemoteDir(activeTabId, activeSession?.remoteCwd || '/')}
            onCreateFolder={async (name) => {
              const target = joinPosix(activeSession?.remoteCwd || '/', name);
              await AppAPI.RemoteMkdir(activeTabId, target);
              await loadRemoteDir(activeTabId, activeSession?.remoteCwd || '/');
            }}
            onCreateFile={async (name) => {
              const target = joinPosix(activeSession?.remoteCwd || '/', name);
              await AppAPI.RemoteCreateFile(activeTabId, target);
              await loadRemoteDir(activeTabId, activeSession?.remoteCwd || '/');
            }}
            onRename={async (entry, newName) => {
              const target = joinPosix(dirnamePosix(entry.path), newName);
              await AppAPI.RemoteRename(activeTabId, entry.path, target);
              await loadRemoteDir(activeTabId, activeSession?.remoteCwd || '/');
            }}
            onDelete={(entries) => handleRequestDelete('remote', entries)}
            onTransferPrimary={handleDownloadEntries}
            onEditFile={(entry) => handleOpenEditor('remote', entry)}
            onChmod={(entry) => setChmodTarget(entry)}
            onProperties={(entry) => setPropsTarget({ entry, kind: 'remote' })}
            onDropFromOtherPane={async (srcKind, paths) => {
              if (srcKind === 'local' && activeSession?.connected) {
                const count = await AppAPI.EnqueueUploads(
                  activeSession.id,
                  paths,
                  activeSession.remoteCwd || '/',
                );
                if (count > 0) {
                  setDrawerOpen(true);
                  setDrawerTab('transfers');
                  pushToast('info', `Queued ${count} upload(s)`);
                }
              }
            }}
            onPickFilesUpload={async () => {
              if (!activeSession?.connected) return;
              const picked = await AppAPI.PickFilesToUpload();
              if (picked && picked.length > 0) {
                const count = await AppAPI.EnqueueUploads(
                  activeSession.id,
                  picked,
                  activeSession.remoteCwd || '/',
                );
                if (count > 0) {
                  setDrawerOpen(true);
                  setDrawerTab('transfers');
                  pushToast('info', `Queued ${count} upload(s)`);
                }
              }
            }}
            onCopyPath={(p) => {
              void navigator.clipboard.writeText(p);
              pushToast('info', 'Copied remote path');
            }}
          />
            </>
          )}
        </main>
      </div>

      <BottomDrawer
        open={drawerOpen}
        activeTab={drawerTab}
        height={drawerHeight}
        jobs={jobs}
        logs={logs}
        activeSession={activeSession}
        resolvedTheme={resolvedTheme}
        vaultStatus={vaultStatus}
        compareActive={compareActive}
        selectionSummary={selectionSummary}
        onToggleOpen={() => setDrawerOpen((o) => !o)}
        onSelectTab={setDrawerTab}
        onResizeHeight={setDrawerHeight}
        onCancelJob={(id) => AppAPI.CancelTransfer(id)}
        onRetryJob={(id) => AppAPI.RetryTransfer(id)}
        onCancelAll={() => AppAPI.CancelAllTransfers()}
        onClearCompleted={() => AppAPI.ClearCompletedTransfers()}
        onClearLogs={() => setLogs([])}
      />

      {/* Modals */}
      {commandOpen && (
        <CommandPalette
          sites={sites}
          canOpenTerminal={canOpenDrawerTerminal}
          onConnectSite={handleConnectSite}
          onNewTab={handleNewTab}
          onToggleLayout={() => setLayoutMode((m) => (m === 'dual' ? 'remote' : 'dual'))}
          onToggleCompare={() => setCompareActive((c) => !c)}
          onOpenTerminal={handleToggleDrawerTerminal}
          onCycleTheme={handleCycleTheme}
          onToggleDrawer={() => setDrawerOpen((o) => !o)}
          onToggleSidebar={() => setSidebarOpen((o) => !o)}
          onRefreshActive={handleRefreshActive}
          onOpenAbout={() => setAboutOpen(true)}
          onCheckUpdates={() => {
            setAboutOpen(true);
            void runUpdateCheck(true);
          }}
          onOpenSettings={() => setSettingsOpen(true)}
          onNewSite={() => setSiteModalDraft({ protocol: 'sftp', port: 22, passiveMode: true })}
          onClose={() => setCommandOpen(false)}
        />
      )}

      {siteModalDraft && (
        <SiteEditorModal
          initial={siteModalDraft}
          onSave={async (site) => {
            await AppAPI.SaveSite(site);
            await refreshVaultAndSites();
            pushToast('success', `Saved site "${site.name}"`);
          }}
          onPickKeyFile={() => AppAPI.PickPrivateKeyFile()}
          onPickLocalFolder={(cur) => AppAPI.PickLocalFolder(cur)}
          onClose={() => setSiteModalDraft(null)}
        />
      )}

      {editorState && (
        <QuickEditorModal
          target={editorState.target}
          initialContent={editorState.content}
          wordWrapDefault={settings?.editorWordWrap ?? true}
          tabSize={settings?.editorTabSize ?? 2}
          onSave={async (content) => {
            if (editorState.target.mode === 'remote' && editorState.target.sessionId) {
              await AppAPI.RemoteWriteText(editorState.target.sessionId, editorState.target.path, content);
              if (activeSession?.connected) {
                await loadRemoteDir(activeSession.id, activeSession.remoteCwd || '/');
              }
              pushToast('success', `Uploaded ${editorState.target.name}`);
            } else {
              await AppAPI.LocalWriteText(editorState.target.path, content);
              await loadLocalDir(activeTabId, currentLocalCwd);
              pushToast('success', `Saved ${editorState.target.name}`);
            }
          }}
          onClose={() => setEditorState(null)}
        />
      )}

      {chmodTarget && activeSession?.connected && (
        <ChmodModal
          entry={chmodTarget}
          onApply={async (modeOctal, recursive) => {
            try {
              await AppAPI.RemoteChmod(activeSession.id, chmodTarget.path, modeOctal, recursive);
              await loadRemoteDir(activeSession.id, activeSession.remoteCwd || '/');
              pushToast('success', `Updated permissions to ${modeOctal}`);
            } catch (err) {
              pushToast('error', `Chmod failed: ${err}`);
            }
          }}
          onClose={() => setChmodTarget(null)}
        />
      )}

      {propsTarget && (
        <PropertiesModal
          entry={propsTarget.entry}
          kind={propsTarget.kind}
          onClose={() => setPropsTarget(null)}
        />
      )}

      {deleteConfirm && (
        <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/50 p-4">
          <div
            className="w-full max-w-sm rounded-lg border overflow-hidden"
            style={{
              backgroundColor: 'var(--bg-surface)',
              borderColor: 'var(--border-strong)',
              boxShadow: 'var(--shadow-modal)',
            }}
          >
            <div
              className="h-10 px-4 border-b flex items-center font-semibold text-[13px]"
              style={{ backgroundColor: 'var(--bg-subtle)', borderColor: 'var(--border-subtle)' }}
            >
              Confirm Delete
            </div>
            <div className="p-4 text-[12px] space-y-2">
              <p>
                Permanently delete{' '}
                <strong>
                  {deleteConfirm.entries.length === 1
                    ? deleteConfirm.entries[0].name
                    : `${deleteConfirm.entries.length} selected items`}
                </strong>{' '}
                from {deleteConfirm.kind}?
              </p>
            </div>
            <div
              className="px-4 py-2.5 border-t flex justify-end gap-2"
              style={{ backgroundColor: 'var(--bg-subtle)', borderColor: 'var(--border-subtle)' }}
            >
              <button
                type="button"
                onClick={() => setDeleteConfirm(null)}
                className="h-7 px-3 rounded border text-[12px]"
                style={{ backgroundColor: 'var(--bg-surface)', borderColor: 'var(--border-subtle)' }}
              >
                Cancel
              </button>
              <button
                type="button"
                onClick={async () => {
                  const payload = deleteConfirm;
                  setDeleteConfirm(null);
                  await performDelete(payload.kind, payload.entries);
                }}
                className="h-7 px-4 rounded text-[12px] font-medium text-white cursor-pointer"
                style={{ backgroundColor: 'var(--danger)' }}
              >
                Delete
              </button>
            </div>
          </div>
        </div>
      )}

      {conflictQueue[0] && (
        <ConflictModal
          conflict={conflictQueue[0]}
          onResolve={async (action, applyToAll) => {
            const cur = conflictQueue[0];
            setConflictQueue((prev) => prev.slice(1));
            await AppAPI.ResolveConflict(cur.conflictId, action, applyToAll);
          }}
        />
      )}

      {hostKeyQueue[0] && (
        <HostKeyModal
          request={hostKeyQueue[0]}
          onResolve={async (trust, remember) => {
            const cur = hostKeyQueue[0];
            setHostKeyQueue((prev) => prev.slice(1));
            await AppAPI.ResolveHostKey(cur.requestId, trust, remember);
            setKnownHosts(await AppAPI.ListKnownHosts());
          }}
        />
      )}

      {vaultPromptOpen && vaultStatus?.locked && (
        <VaultUnlockModal
          onUnlock={async (pw) => {
            await AppAPI.UnlockVault(pw);
            setVaultPromptOpen(false);
            await refreshVaultAndSites();
            pushToast('success', 'Vault unlocked');
          }}
          onClose={() => setVaultPromptOpen(false)}
        />
      )}

      {settingsOpen && settings && (
        <SettingsModal
          settings={settings}
          vaultStatus={vaultStatus}
          knownHosts={knownHosts}
          onSaveSettings={async (next) => {
            const saved = await AppAPI.SaveSettings(next);
            setSettings(saved);
            pushToast('success', 'Settings saved');
          }}
          onSetMasterPassword={async (pw) => {
            await AppAPI.SetMasterPassword(pw);
            await refreshVaultAndSites();
          }}
          onChangeMasterPassword={async (oldPw, newPw) => {
            await AppAPI.ChangeMasterPassword(oldPw, newPw);
            await refreshVaultAndSites();
          }}
          onRemoveMasterPassword={async (oldPw) => {
            await AppAPI.RemoveMasterPassword(oldPw);
            await refreshVaultAndSites();
          }}
          onRemoveKnownHost={async (hp) => {
            await AppAPI.RemoveKnownHost(hp);
            setKnownHosts(await AppAPI.ListKnownHosts());
          }}
          onImportSites={async () => {
            const n = await AppAPI.ImportSites();
            if (n > 0) {
              await refreshVaultAndSites();
              pushToast('success', `Imported ${n} site(s)`);
            }
          }}
          onExportSites={async (includeSecrets) => {
            const p = await AppAPI.ExportSites(includeSecrets);
            if (p) pushToast('success', `Exported to ${p}`);
          }}
          onClose={() => setSettingsOpen(false)}
        />
      )}

      {aboutOpen && (
        <AboutModal
          appInfo={appInfo}
          updateResult={updateResult}
          updateProgress={updateProgress}
          checkingUpdate={checkingUpdate}
          applyingUpdate={applyingUpdate}
          onCheckUpdate={() => void runUpdateCheck(true)}
          onApplyUpdate={() => void handleApplyUpdate()}
          onOpenURL={(url) => AppAPI.OpenExternalURL(url)}
          onClose={() => setAboutOpen(false)}
        />
      )}

      <ToastContainer
        toasts={toasts}
        onDismiss={(id) => setToasts((prev) => prev.filter((t) => t.id !== id))}
      />
    </div>
  );
}

export default App;
