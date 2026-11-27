import React, { useState } from 'react';
import { X, Trash2, Shield, Lock, Download, Upload } from 'lucide-react';
import { storage } from '../../wailsjs/go/models';

interface SettingsModalProps {
  settings: storage.AppSettings;
  vaultStatus: storage.VaultStatus | null;
  knownHosts: storage.KnownHostEntry[];
  onSaveSettings: (next: storage.AppSettings) => Promise<void>;
  onSetMasterPassword: (pw: string) => Promise<void>;
  onChangeMasterPassword: (oldPw: string, newPw: string) => Promise<void>;
  onRemoveMasterPassword: (oldPw: string) => Promise<void>;
  onRemoveKnownHost: (hostPort: string) => Promise<void>;
  onImportSites: () => Promise<void>;
  onExportSites: (includeSecrets: boolean) => Promise<void>;
  onClose: () => void;
}

export const SettingsModal: React.FC<SettingsModalProps> = ({
  settings,
  vaultStatus,
  knownHosts,
  onSaveSettings,
  onSetMasterPassword,
  onChangeMasterPassword,
  onRemoveMasterPassword,
  onRemoveKnownHost,
  onImportSites,
  onExportSites,
  onClose,
}) => {
  const [tab, setTab] = useState<'general' | 'security' | 'hosts' | 'backup'>('general');
  const [draft, setDraft] = useState<storage.AppSettings>(() => storage.AppSettings.createFrom(settings));
  const [saving, setSaving] = useState(false);

  const [oldPw, setOldPw] = useState('');
  const [newPw, setNewPw] = useState('');
  const [secMsg, setSecMsg] = useState('');
  const [secErr, setSecErr] = useState('');
  const [exportSecrets, setExportSecrets] = useState(true);

  const handleSaveGeneral = async (e: React.FormEvent) => {
    e.preventDefault();
    setSaving(true);
    try {
      await onSaveSettings(draft);
      onClose();
    } finally {
      setSaving(false);
    }
  };

  const handleMasterAction = async (mode: 'set' | 'change' | 'remove') => {
    setSecErr('');
    setSecMsg('');
    try {
      if (mode === 'set') {
        await onSetMasterPassword(newPw);
        setSecMsg('Master password enabled on portable vault.');
      } else if (mode === 'change') {
        await onChangeMasterPassword(oldPw, newPw);
        setSecMsg('Master password updated.');
      } else {
        await onRemoveMasterPassword(oldPw);
        setSecMsg('Master password removed (using automatic portable encryption).');
      }
      setOldPw('');
      setNewPw('');
    } catch (err) {
      setSecErr(String(err));
    }
  };

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/50 p-4">
      <div
        className="w-full max-w-2xl rounded-lg border overflow-hidden flex flex-col max-h-[82vh]"
        style={{
          backgroundColor: 'var(--bg-surface)',
          borderColor: 'var(--border-strong)',
          boxShadow: 'var(--shadow-modal)',
        }}
      >
        {/* Header */}
        <div
          className="h-10 px-4 border-b flex items-center justify-between shrink-0"
          style={{ backgroundColor: 'var(--bg-subtle)', borderColor: 'var(--border-subtle)' }}
        >
          <span className="text-[13px] font-semibold">WinFTP Settings</span>
          <button type="button" onClick={onClose} style={{ color: 'var(--text-secondary)' }}>
            <X size={15} />
          </button>
        </div>

        {/* Subtabs */}
        <div
          className="px-4 pt-2 border-b flex items-center gap-2 text-[12px] shrink-0"
          style={{ backgroundColor: 'var(--bg-subtle)', borderColor: 'var(--border-subtle)' }}
        >
          {[
            ['general', 'General & Transfers'],
            ['security', 'Portable Vault'],
            ['hosts', `Known Hosts (${knownHosts.length})`],
            ['backup', 'Import / Export'],
          ].map(([id, label]) => (
            <button
              key={id}
              type="button"
              onClick={() => setTab(id as typeof tab)}
              className="px-3 py-1.5 rounded-t border border-b-0 font-medium cursor-pointer"
              style={{
                backgroundColor: tab === id ? 'var(--bg-surface)' : 'transparent',
                borderColor: tab === id ? 'var(--border-subtle)' : 'transparent',
                color: tab === id ? 'var(--text-primary)' : 'var(--text-secondary)',
              }}
            >
              {label}
            </button>
          ))}
        </div>

        {/* Body */}
        <div className="flex-1 overflow-y-auto p-4 text-[12px]">
          {tab === 'general' && (
            <form id="general-settings-form" onSubmit={handleSaveGeneral} className="space-y-4">
              <div className="grid grid-cols-2 gap-4">
                <div>
                  <label className="block text-[11px] font-medium mb-1" style={{ color: 'var(--text-secondary)' }}>
                    Theme
                  </label>
                  <select
                    value={draft.theme}
                    onChange={(e) => setDraft({ ...draft, theme: e.target.value })}
                    className="w-full h-8 px-2 rounded border"
                    style={{ backgroundColor: 'var(--bg-canvas)', borderColor: 'var(--border-subtle)' }}
                  >
                    <option value="system">Follow Windows Theme</option>
                    <option value="light">Paper Light</option>
                    <option value="dark">Obsidian Dark</option>
                  </select>
                </div>

                <div>
                  <label className="block text-[11px] font-medium mb-1" style={{ color: 'var(--text-secondary)' }}>
                    Default Pane Layout
                  </label>
                  <select
                    value={draft.defaultLayout}
                    onChange={(e) => setDraft({ ...draft, defaultLayout: e.target.value })}
                    className="w-full h-8 px-2 rounded border"
                    style={{ backgroundColor: 'var(--bg-canvas)', borderColor: 'var(--border-subtle)' }}
                  >
                    <option value="dual">Dual-Pane (Local | Remote)</option>
                    <option value="remote">Remote-Only</option>
                  </select>
                </div>
              </div>

              <div className="grid grid-cols-2 gap-4">
                <div>
                  <label className="block text-[11px] font-medium mb-1" style={{ color: 'var(--text-secondary)' }}>
                    Max Concurrent Transfers (1–8)
                  </label>
                  <input
                    type="number"
                    min={1}
                    max={8}
                    value={draft.maxConcurrentTransfers}
                    onChange={(e) => setDraft({ ...draft, maxConcurrentTransfers: Number(e.target.value) })}
                    className="w-full h-8 px-2 rounded border font-mono-code"
                    style={{ backgroundColor: 'var(--bg-canvas)', borderColor: 'var(--border-subtle)' }}
                  />
                </div>

                <div>
                  <label className="block text-[11px] font-medium mb-1" style={{ color: 'var(--text-secondary)' }}>
                    File Conflict Policy
                  </label>
                  <select
                    value={draft.defaultConflictAction}
                    onChange={(e) => setDraft({ ...draft, defaultConflictAction: e.target.value })}
                    className="w-full h-8 px-2 rounded border"
                    style={{ backgroundColor: 'var(--bg-canvas)', borderColor: 'var(--border-subtle)' }}
                  >
                    <option value="ask">Ask Every Time</option>
                    <option value="overwrite_newer">Overwrite if Newer</option>
                    <option value="overwrite">Always Overwrite</option>
                    <option value="skip">Always Skip</option>
                  </select>
                </div>
              </div>

              <div className="grid grid-cols-2 gap-4">
                <div>
                  <label className="block text-[11px] font-medium mb-1" style={{ color: 'var(--text-secondary)' }}>
                    Keep-Alive Interval (seconds, 0 = off)
                  </label>
                  <input
                    type="number"
                    min={0}
                    max={300}
                    value={draft.keepAliveSeconds}
                    onChange={(e) => setDraft({ ...draft, keepAliveSeconds: Number(e.target.value) })}
                    className="w-full h-8 px-2 rounded border font-mono-code"
                    style={{ backgroundColor: 'var(--bg-canvas)', borderColor: 'var(--border-subtle)' }}
                  />
                </div>
                <div>
                  <label className="block text-[11px] font-medium mb-1" style={{ color: 'var(--text-secondary)' }}>
                    Quick Editor Tab Size
                  </label>
                  <input
                    type="number"
                    min={2}
                    max={8}
                    value={draft.editorTabSize}
                    onChange={(e) => setDraft({ ...draft, editorTabSize: Number(e.target.value) })}
                    className="w-full h-8 px-2 rounded border font-mono-code"
                    style={{ backgroundColor: 'var(--bg-canvas)', borderColor: 'var(--border-subtle)' }}
                  />
                </div>
              </div>

              <div className="space-y-2 pt-1">
                <label className="flex items-center gap-2 cursor-pointer">
                  <input
                    type="checkbox"
                    checked={draft.showHiddenFiles}
                    onChange={(e) => setDraft({ ...draft, showHiddenFiles: e.target.checked })}
                  />
                  <span>Show hidden files & dotfiles</span>
                </label>
                <label className="flex items-center gap-2 cursor-pointer">
                  <input
                    type="checkbox"
                    checked={draft.confirmDelete}
                    onChange={(e) => setDraft({ ...draft, confirmDelete: e.target.checked })}
                  />
                  <span>Confirm before deleting files and folders</span>
                </label>
                <label className="flex items-center gap-2 cursor-pointer">
                  <input
                    type="checkbox"
                    checked={draft.editorWordWrap}
                    onChange={(e) => setDraft({ ...draft, editorWordWrap: e.target.checked })}
                  />
                  <span>Enable word wrap in Quick Editor by default</span>
                </label>
                <label className="flex items-center gap-2 cursor-pointer">
                  <input
                    type="checkbox"
                    checked={draft.autoCheckUpdates}
                    onChange={(e) => setDraft({ ...draft, autoCheckUpdates: e.target.checked })}
                  />
                  <span>Automatically check for GitHub updates on startup</span>
                </label>
              </div>
            </form>
          )}

          {tab === 'security' && (
            <div className="space-y-4">
              <div
                className="p-3 rounded border space-y-1"
                style={{ backgroundColor: 'var(--bg-canvas)', borderColor: 'var(--border-subtle)' }}
              >
                <div className="font-semibold flex items-center gap-1.5">
                  <Lock size={13} style={{ color: 'var(--accent)' }} />
                  <span>Portable Vault Location</span>
                </div>
                <div className="font-mono-code text-[11px] break-all select-text" style={{ color: 'var(--text-secondary)' }}>
                  {vaultStatus?.dataDir || '—'}
                </div>
                <div className="text-[11px]" style={{ color: 'var(--text-muted)' }}>
                  Encryption: AES-256-GCM ({vaultStatus?.masterPasswordEnabled ? 'Master Password (Argon2id)' : 'Automatic Portable Key'})
                </div>
              </div>

              {vaultStatus?.locked ? (
                <div className="p-3 rounded border" style={{ borderColor: 'var(--warning)', color: 'var(--warning)' }}>
                  Unlock the vault first to change Master Password settings.
                </div>
              ) : vaultStatus?.masterPasswordEnabled ? (
                <div className="space-y-3">
                  <div className="font-medium">Change or Remove Master Password</div>
                  <div className="grid grid-cols-2 gap-2">
                    <input
                      type="password"
                      value={oldPw}
                      onChange={(e) => setOldPw(e.target.value)}
                      placeholder="Current Master Password"
                      className="h-8 px-2.5 rounded border"
                      style={{ backgroundColor: 'var(--bg-canvas)', borderColor: 'var(--border-subtle)' }}
                    />
                    <input
                      type="password"
                      value={newPw}
                      onChange={(e) => setNewPw(e.target.value)}
                      placeholder="New Master Password"
                      className="h-8 px-2.5 rounded border"
                      style={{ backgroundColor: 'var(--bg-canvas)', borderColor: 'var(--border-subtle)' }}
                    />
                  </div>
                  <div className="flex items-center gap-2">
                    <button
                      type="button"
                      disabled={!oldPw || !newPw}
                      onClick={() => handleMasterAction('change')}
                      className="h-7 px-3 rounded text-white font-medium disabled:opacity-50 cursor-pointer"
                      style={{ backgroundColor: 'var(--accent)' }}
                    >
                      Update Password
                    </button>
                    <button
                      type="button"
                      disabled={!oldPw}
                      onClick={() => handleMasterAction('remove')}
                      className="h-7 px-3 rounded border disabled:opacity-50 cursor-pointer"
                      style={{ borderColor: 'var(--danger)', color: 'var(--danger)' }}
                    >
                      Remove Master Password
                    </button>
                  </div>
                </div>
              ) : (
                <div className="space-y-3">
                  <div className="font-medium">Set Optional Master Password</div>
                  <p className="text-[11px]" style={{ color: 'var(--text-muted)' }}>
                    Adding a Master Password protects your portable vault with Argon2id + AES-256-GCM whenever moved between computers or USB drives.
                  </p>
                  <div className="flex items-center gap-2">
                    <input
                      type="password"
                      value={newPw}
                      onChange={(e) => setNewPw(e.target.value)}
                      placeholder="New Master Password"
                      className="flex-1 h-8 px-2.5 rounded border"
                      style={{ backgroundColor: 'var(--bg-canvas)', borderColor: 'var(--border-subtle)' }}
                    />
                    <button
                      type="button"
                      disabled={!newPw}
                      onClick={() => handleMasterAction('set')}
                      className="h-8 px-3 rounded text-white font-medium disabled:opacity-50 cursor-pointer"
                      style={{ backgroundColor: 'var(--accent)' }}
                    >
                      Enable Master Password
                    </button>
                  </div>
                </div>
              )}

              {secMsg && (
                <div className="text-[11px]" style={{ color: 'var(--success)' }}>
                  {secMsg}
                </div>
              )}
              {secErr && (
                <div className="text-[11px]" style={{ color: 'var(--danger)' }}>
                  {secErr}
                </div>
              )}
            </div>
          )}

          {tab === 'hosts' && (
            <div className="space-y-2">
              {knownHosts.length === 0 ? (
                <div className="py-10 text-center" style={{ color: 'var(--text-muted)' }}>
                  <Shield size={20} className="mx-auto mb-2 opacity-40" />
                  No trusted SFTP host keys saved yet.
                </div>
              ) : (
                knownHosts.map((h) => (
                  <div
                    key={h.hostPort}
                    className="p-2.5 rounded border flex items-center justify-between gap-3"
                    style={{ backgroundColor: 'var(--bg-canvas)', borderColor: 'var(--border-subtle)' }}
                  >
                    <div className="min-w-0">
                      <div className="font-mono-code font-semibold">{h.hostPort}</div>
                      <div className="font-mono-code text-[10px] truncate" style={{ color: 'var(--text-muted)' }}>
                        {h.keyType} · {h.fingerprint}
                      </div>
                    </div>
                    <button
                      type="button"
                      onClick={() => onRemoveKnownHost(h.hostPort)}
                      title="Forget Host Key"
                      className="p-1.5 rounded hover:bg-red-500/15"
                      style={{ color: 'var(--danger)' }}
                    >
                      <Trash2 size={13} />
                    </button>
                  </div>
                ))
              )}
            </div>
          )}

          {tab === 'backup' && (
            <div className="space-y-4">
              <div
                className="p-3 rounded border space-y-2"
                style={{ backgroundColor: 'var(--bg-canvas)', borderColor: 'var(--border-subtle)' }}
              >
                <div className="font-semibold">Export Server Profiles (JSON)</div>
                <p className="text-[11px]" style={{ color: 'var(--text-muted)' }}>
                  Back up or share your saved servers as a JSON file.
                </p>
                <label className="flex items-center gap-2 cursor-pointer">
                  <input
                    type="checkbox"
                    checked={exportSecrets}
                    onChange={(e) => setExportSecrets(e.target.checked)}
                  />
                  <span>Include passwords & key passphrases in exported JSON</span>
                </label>
                <button
                  type="button"
                  onClick={() => onExportSites(exportSecrets)}
                  className="h-7 px-3 rounded text-white font-medium inline-flex items-center gap-1.5 cursor-pointer"
                  style={{ backgroundColor: 'var(--accent)' }}
                >
                  <Upload size={12} />
                  <span>Export JSON...</span>
                </button>
              </div>

              <div
                className="p-3 rounded border space-y-2"
                style={{ backgroundColor: 'var(--bg-canvas)', borderColor: 'var(--border-subtle)' }}
              >
                <div className="font-semibold">Import Server Profiles (JSON)</div>
                <p className="text-[11px]" style={{ color: 'var(--text-muted)' }}>
                  Merge profiles from an exported WinFTP JSON file into your portable vault.
                </p>
                <button
                  type="button"
                  onClick={onImportSites}
                  className="h-7 px-3 rounded border font-medium inline-flex items-center gap-1.5 cursor-pointer"
                  style={{ backgroundColor: 'var(--bg-surface)', borderColor: 'var(--border-subtle)' }}
                >
                  <Download size={12} />
                  <span>Import JSON...</span>
                </button>
              </div>
            </div>
          )}
        </div>

        {/* Footer */}
        <div
          className="px-4 py-2.5 border-t flex items-center justify-end gap-2 shrink-0"
          style={{ backgroundColor: 'var(--bg-subtle)', borderColor: 'var(--border-subtle)' }}
        >
          <button
            type="button"
            onClick={onClose}
            className="h-7 px-3 rounded border text-[12px] cursor-pointer"
            style={{ backgroundColor: 'var(--bg-surface)', borderColor: 'var(--border-subtle)' }}
          >
            Close
          </button>
          {tab === 'general' && (
            <button
              type="submit"
              form="general-settings-form"
              disabled={saving}
              className="h-7 px-4 rounded text-[12px] font-medium text-white cursor-pointer"
              style={{ backgroundColor: 'var(--accent)' }}
            >
              {saving ? 'Saving...' : 'Save Settings'}
            </button>
          )}
        </div>
      </div>
    </div>
  );
};
