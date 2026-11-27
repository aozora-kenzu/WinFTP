import React, { useState } from 'react';
import { X, FolderOpen } from 'lucide-react';
import { storage } from '../../wailsjs/go/models';
import { defaultPortForProtocol } from '../utils/format';

interface SiteEditorModalProps {
  initial: Partial<storage.SiteProfile>;
  onSave: (site: storage.SiteProfile) => Promise<void>;
  onPickKeyFile: () => Promise<string>;
  onPickLocalFolder: (current: string) => Promise<string>;
  onClose: () => void;
}

const SITE_COLORS = ['#084CCF', '#16A34A', '#D97706', '#DC2626', '#7C3AED', '#0D9488'];

export const SiteEditorModal: React.FC<SiteEditorModalProps> = ({
  initial,
  onSave,
  onPickKeyFile,
  onPickLocalFolder,
  onClose,
}) => {
  const [name, setName] = useState(initial.name || '');
  const [group, setGroup] = useState(initial.group || 'Servers');
  const [color, setColor] = useState(initial.color || '#084CCF');
  const [protocol, setProtocol] = useState(initial.protocol || 'sftp');
  const [host, setHost] = useState(initial.host || '');
  const [port, setPort] = useState(initial.port || defaultPortForProtocol(initial.protocol || 'sftp'));
  const [username, setUsername] = useState(initial.username || '');
  const [authType, setAuthType] = useState(initial.authType || 'password');
  const [password, setPassword] = useState(initial.password || '');
  const [privateKeyPath, setPrivateKeyPath] = useState(initial.privateKeyPath || '');
  const [passphrase, setPassphrase] = useState(initial.passphrase || '');
  const [remotePath, setRemotePath] = useState(initial.remotePath || '/');
  const [localPath, setLocalPath] = useState(initial.localPath || '');
  const [allowInsecureTls, setAllowInsecureTls] = useState(!!initial.allowInsecureTls);
  const [passiveMode, setPassiveMode] = useState(initial.passiveMode !== false);
  const [timeoutSec, setTimeoutSec] = useState(initial.timeoutSec || 15);
  const [saving, setSaving] = useState(false);

  const handleProtocolChange = (p: string) => {
    const prevDefault = defaultPortForProtocol(protocol);
    setProtocol(p);
    if (port === prevDefault) {
      setPort(defaultPortForProtocol(p));
    }
    if (p !== 'sftp' && p !== 'ssh') {
      setAuthType('password');
    }
  };

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!host.trim()) return;
    setSaving(true);
    try {
      await onSave(
        storage.SiteProfile.createFrom({
          id: initial.id || '',
          name: name.trim() || host.trim(),
          group: group.trim() || 'Servers',
          color,
          protocol,
          host: host.trim(),
          port: Number(port) || defaultPortForProtocol(protocol),
          username: username.trim(),
          password,
          authType: protocol === 'sftp' || protocol === 'ssh' ? authType : 'password',
          privateKeyPath: privateKeyPath.trim(),
          passphrase,
          remotePath: remotePath.trim() || '/',
          localPath: localPath.trim(),
          allowInsecureTls,
          passiveMode,
          timeoutSec: Number(timeoutSec) || 15,
        }),
      );
      onClose();
    } finally {
      setSaving(false);
    }
  };

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/50 p-4">
      <form
        onSubmit={handleSubmit}
        className="w-full max-w-lg rounded-lg border overflow-hidden"
        style={{
          backgroundColor: 'var(--bg-surface)',
          borderColor: 'var(--border-strong)',
          boxShadow: 'var(--shadow-modal)',
        }}
      >
        <div
          className="h-10 px-4 border-b flex items-center justify-between"
          style={{ backgroundColor: 'var(--bg-subtle)', borderColor: 'var(--border-subtle)' }}
        >
          <span className="text-[13px] font-semibold">
            {initial.id ? 'Edit Server Profile' : 'New Server Profile'}
          </span>
          <button type="button" onClick={onClose} style={{ color: 'var(--text-secondary)' }}>
            <X size={15} />
          </button>
        </div>

        <div className="p-4 space-y-3 text-[12px] max-h-[75vh] overflow-y-auto">
          <div className="grid grid-cols-2 gap-3">
            <div>
              <label className="block text-[11px] font-medium mb-1" style={{ color: 'var(--text-secondary)' }}>
                Site Name
              </label>
              <input
                type="text"
                value={name}
                onChange={(e) => setName(e.target.value)}
                placeholder="Production Web"
                className="w-full h-7 px-2 rounded border"
                style={{ backgroundColor: 'var(--bg-canvas)', borderColor: 'var(--border-subtle)' }}
              />
            </div>
            <div>
              <label className="block text-[11px] font-medium mb-1" style={{ color: 'var(--text-secondary)' }}>
                Group
              </label>
              <input
                type="text"
                value={group}
                onChange={(e) => setGroup(e.target.value)}
                placeholder="Servers"
                className="w-full h-7 px-2 rounded border"
                style={{ backgroundColor: 'var(--bg-canvas)', borderColor: 'var(--border-subtle)' }}
              />
            </div>
          </div>

          <div className="flex items-center gap-2">
            <span className="text-[11px] font-medium" style={{ color: 'var(--text-secondary)' }}>
              Tag Color:
            </span>
            {SITE_COLORS.map((c) => (
              <button
                key={c}
                type="button"
                onClick={() => setColor(c)}
                className={`w-4 h-4 rounded-full cursor-pointer ${color === c ? 'ring-2 ring-offset-1' : ''}`}
                style={{ backgroundColor: c }}
              />
            ))}
          </div>

          <div className="grid grid-cols-12 gap-2">
            <div className="col-span-4">
              <label className="block text-[11px] font-medium mb-1" style={{ color: 'var(--text-secondary)' }}>
                Protocol
              </label>
              <select
                value={protocol}
                onChange={(e) => handleProtocolChange(e.target.value)}
                className="w-full h-7 px-2 rounded border font-mono-code"
                style={{ backgroundColor: 'var(--bg-canvas)', borderColor: 'var(--border-subtle)' }}
              >
                <option value="sftp">SFTP (SSH)</option>
                <option value="ssh">SSH (Terminal)</option>
                <option value="ftps_explicit">FTPS (Explicit)</option>
                <option value="ftps_implicit">FTPS (Implicit)</option>
                <option value="ftp">FTP (Plain)</option>
              </select>
            </div>
            <div className="col-span-6">
              <label className="block text-[11px] font-medium mb-1" style={{ color: 'var(--text-secondary)' }}>
                Host *
              </label>
              <input
                required
                type="text"
                value={host}
                onChange={(e) => setHost(e.target.value)}
                placeholder="files.example.com"
                className="w-full h-7 px-2 rounded border font-mono-code"
                style={{ backgroundColor: 'var(--bg-canvas)', borderColor: 'var(--border-subtle)' }}
              />
            </div>
            <div className="col-span-2">
              <label className="block text-[11px] font-medium mb-1" style={{ color: 'var(--text-secondary)' }}>
                Port
              </label>
              <input
                type="number"
                value={port}
                onChange={(e) => setPort(Number(e.target.value))}
                className="w-full h-7 px-2 rounded border font-mono-code tabular-nums"
                style={{ backgroundColor: 'var(--bg-canvas)', borderColor: 'var(--border-subtle)' }}
              />
            </div>
          </div>

          <div className="grid grid-cols-2 gap-3">
            <div>
              <label className="block text-[11px] font-medium mb-1" style={{ color: 'var(--text-secondary)' }}>
                Username
              </label>
              <input
                type="text"
                value={username}
                onChange={(e) => setUsername(e.target.value)}
                placeholder="deploy"
                className="w-full h-7 px-2 rounded border"
                style={{ backgroundColor: 'var(--bg-canvas)', borderColor: 'var(--border-subtle)' }}
              />
            </div>
            {(protocol === 'sftp' || protocol === 'ssh') && (
              <div>
                <label className="block text-[11px] font-medium mb-1" style={{ color: 'var(--text-secondary)' }}>
                  Auth Method
                </label>
                <select
                  value={authType}
                  onChange={(e) => setAuthType(e.target.value)}
                  className="w-full h-7 px-2 rounded border"
                  style={{ backgroundColor: 'var(--bg-canvas)', borderColor: 'var(--border-subtle)' }}
                >
                  <option value="password">Password</option>
                  <option value="key">SSH Private Key</option>
                </select>
              </div>
            )}
          </div>

          {(protocol === 'sftp' || protocol === 'ssh') && authType === 'key' ? (
            <div className="grid grid-cols-2 gap-3">
              <div>
                <label className="block text-[11px] font-medium mb-1" style={{ color: 'var(--text-secondary)' }}>
                  Private Key Path
                </label>
                <div className="flex gap-1">
                  <input
                    type="text"
                    value={privateKeyPath}
                    onChange={(e) => setPrivateKeyPath(e.target.value)}
                    placeholder="C:\Users\...\id_ed25519"
                    className="flex-1 h-7 px-2 rounded border font-mono-code text-[11px]"
                    style={{ backgroundColor: 'var(--bg-canvas)', borderColor: 'var(--border-subtle)' }}
                  />
                  <button
                    type="button"
                    onClick={async () => {
                      const p = await onPickKeyFile();
                      if (p) setPrivateKeyPath(p);
                    }}
                    className="h-7 px-2 rounded border"
                    style={{ backgroundColor: 'var(--bg-subtle)', borderColor: 'var(--border-subtle)' }}
                  >
                    <FolderOpen size={13} />
                  </button>
                </div>
              </div>
              <div>
                <label className="block text-[11px] font-medium mb-1" style={{ color: 'var(--text-secondary)' }}>
                  Key Passphrase (optional)
                </label>
                <input
                  type="password"
                  value={passphrase}
                  onChange={(e) => setPassphrase(e.target.value)}
                  className="w-full h-7 px-2 rounded border"
                  style={{ backgroundColor: 'var(--bg-canvas)', borderColor: 'var(--border-subtle)' }}
                />
              </div>
            </div>
          ) : (
            <div>
              <label className="block text-[11px] font-medium mb-1" style={{ color: 'var(--text-secondary)' }}>
                Password
              </label>
              <input
                type="password"
                value={password}
                onChange={(e) => setPassword(e.target.value)}
                className="w-full h-7 px-2 rounded border"
                style={{ backgroundColor: 'var(--bg-canvas)', borderColor: 'var(--border-subtle)' }}
              />
            </div>
          )}

          <div className="grid grid-cols-2 gap-3">
            <div>
              <label className="block text-[11px] font-medium mb-1" style={{ color: 'var(--text-secondary)' }}>
                Initial Remote Path
              </label>
              <input
                type="text"
                value={remotePath}
                onChange={(e) => setRemotePath(e.target.value)}
                placeholder="/var/www"
                className="w-full h-7 px-2 rounded border font-mono-code"
                style={{ backgroundColor: 'var(--bg-canvas)', borderColor: 'var(--border-subtle)' }}
              />
            </div>
            <div>
              <label className="block text-[11px] font-medium mb-1" style={{ color: 'var(--text-secondary)' }}>
                Initial Local Folder
              </label>
              <div className="flex gap-1">
                <input
                  type="text"
                  value={localPath}
                  onChange={(e) => setLocalPath(e.target.value)}
                  placeholder="Default home folder"
                  className="flex-1 h-7 px-2 rounded border font-mono-code text-[11px]"
                  style={{ backgroundColor: 'var(--bg-canvas)', borderColor: 'var(--border-subtle)' }}
                />
                <button
                  type="button"
                  onClick={async () => {
                    const p = await onPickLocalFolder(localPath);
                    if (p) setLocalPath(p);
                  }}
                  className="h-7 px-2 rounded border"
                  style={{ backgroundColor: 'var(--bg-subtle)', borderColor: 'var(--border-subtle)' }}
                >
                  <FolderOpen size={13} />
                </button>
              </div>
            </div>
          </div>

          <div className="flex flex-wrap items-center gap-4 pt-1">
            {(protocol === 'ftps_explicit' || protocol === 'ftps_implicit') && (
              <label className="inline-flex items-center gap-1.5 cursor-pointer">
                <input
                  type="checkbox"
                  checked={allowInsecureTls}
                  onChange={(e) => setAllowInsecureTls(e.target.checked)}
                />
                <span>Allow self-signed TLS certificate</span>
              </label>
            )}
            {protocol !== 'sftp' && protocol !== 'ssh' && (
              <label className="inline-flex items-center gap-1.5 cursor-pointer">
                <input
                  type="checkbox"
                  checked={passiveMode}
                  onChange={(e) => setPassiveMode(e.target.checked)}
                />
                <span>Passive Mode (PASV)</span>
              </label>
            )}
            <label className="inline-flex items-center gap-1.5 ml-auto">
              <span style={{ color: 'var(--text-secondary)' }}>Timeout (s):</span>
              <input
                type="number"
                min={5}
                max={120}
                value={timeoutSec}
                onChange={(e) => setTimeoutSec(Number(e.target.value))}
                className="w-14 h-6 px-1.5 rounded border font-mono-code"
                style={{ backgroundColor: 'var(--bg-canvas)', borderColor: 'var(--border-subtle)' }}
              />
            </label>
          </div>
        </div>

        <div
          className="px-4 py-2.5 border-t flex items-center justify-end gap-2"
          style={{ backgroundColor: 'var(--bg-subtle)', borderColor: 'var(--border-subtle)' }}
        >
          <button
            type="button"
            onClick={onClose}
            className="h-7 px-3 rounded border text-[12px] cursor-pointer"
            style={{ backgroundColor: 'var(--bg-surface)', borderColor: 'var(--border-subtle)' }}
          >
            Cancel
          </button>
          <button
            type="submit"
            disabled={saving || !host.trim()}
            className="h-7 px-4 rounded text-[12px] font-medium text-white cursor-pointer disabled:opacity-50"
            style={{ backgroundColor: 'var(--accent)' }}
          >
            {saving ? 'Saving...' : 'Save Site'}
          </button>
        </div>
      </form>
    </div>
  );
};
