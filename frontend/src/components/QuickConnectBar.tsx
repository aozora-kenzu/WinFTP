import React, { useState, useEffect } from 'react';
import { Plug, Unplug, BookmarkPlus, KeyRound, Eye, EyeOff, Loader2 } from 'lucide-react';
import { main, session } from '../../wailsjs/go/models';
import { defaultPortForProtocol } from '../utils/format';

interface QuickConnectBarProps {
  activeSession?: session.SessionInfo;
  connecting: boolean;
  onConnect: (req: main.ConnectRequest) => void;
  onDisconnect: () => void;
  onSaveAsSite: (draft: main.ConnectRequest) => void;
  onPickKeyFile: () => Promise<string>;
}

export const QuickConnectBar: React.FC<QuickConnectBarProps> = ({
  activeSession,
  connecting,
  onConnect,
  onDisconnect,
  onSaveAsSite,
  onPickKeyFile,
}) => {
  const [protocol, setProtocol] = useState<string>('sftp');
  const [host, setHost] = useState<string>('');
  const [port, setPort] = useState<number>(22);
  const [portTouched, setPortTouched] = useState<boolean>(false);
  const [username, setUsername] = useState<string>('');
  const [password, setPassword] = useState<string>('');
  const [authType, setAuthType] = useState<'password' | 'key'>('password');
  const [privateKeyPath, setPrivateKeyPath] = useState<string>('');
  const [showPass, setShowPass] = useState<boolean>(false);

  useEffect(() => {
    if (activeSession && activeSession.host) {
      const nextProto = activeSession.protocol || 'sftp';
      setProtocol(nextProto);
      setHost(activeSession.host);
      setPort(activeSession.port || defaultPortForProtocol(nextProto));
      setPortTouched(true);
      setUsername(activeSession.username || '');
    } else {
      setProtocol('sftp');
      setHost('');
      setPort(22);
      setPortTouched(false);
      setUsername('');
      setPassword('');
      setAuthType('password');
      setPrivateKeyPath('');
    }
  }, [
    activeSession?.id,
    activeSession?.connected,
    activeSession?.host,
    activeSession?.protocol,
    activeSession?.port,
    activeSession?.username,
  ]);

  const handleProtocolChange = (nextProto: string) => {
    setProtocol(nextProto);
    if (!portTouched) {
      setPort(defaultPortForProtocol(nextProto));
    }
    if (nextProto !== 'sftp' && nextProto !== 'ssh') {
      setAuthType('password');
    }
  };

  const buildRequest = (): main.ConnectRequest =>
    main.ConnectRequest.createFrom({
      siteId: '',
      name: host.trim(),
      color: '#084CCF',
      protocol,
      host: host.trim(),
      port: Number(port) || defaultPortForProtocol(protocol),
      username: username.trim(),
      password,
      authType: protocol === 'sftp' || protocol === 'ssh' ? authType : 'password',
      privateKeyPath,
      passphrase: '',
      remotePath: '',
      allowInsecureTls: false,
      passiveMode: true,
      timeoutSec: 15,
    });

  const isConnected = !!activeSession?.connected;

  const handleSubmit = (e: React.FormEvent) => {
    e.preventDefault();
    if (isConnected) {
      onDisconnect();
      return;
    }
    if (!host.trim() || connecting) return;
    onConnect(buildRequest());
  };

  return (
    <form
      onSubmit={handleSubmit}
      className="h-[38px] shrink-0 flex items-center gap-1.5 px-2.5 border-b text-[12px]"
      style={{
        backgroundColor: 'var(--bg-surface)',
        borderColor: 'var(--border-subtle)',
      }}
    >
      <span className="text-[11px] font-medium uppercase tracking-wider shrink-0" style={{ color: 'var(--text-muted)' }}>
        Quick
      </span>

      <select
        value={protocol}
        disabled={isConnected || connecting}
        onChange={(e) => handleProtocolChange(e.target.value)}
        className="h-[26px] px-1.5 rounded border text-[12px] font-mono-code shrink-0 disabled:opacity-60"
        style={{
          backgroundColor: 'var(--bg-subtle)',
          borderColor: 'var(--border-subtle)',
          color: 'var(--text-primary)',
        }}
      >
        <option value="sftp">SFTP</option>
        <option value="ssh">SSH (Terminal)</option>
        <option value="ftps_explicit">FTPS (Explicit)</option>
        <option value="ftps_implicit">FTPS (Implicit)</option>
        <option value="ftp">FTP</option>
      </select>

      <input
        type="text"
        value={host}
        disabled={isConnected || connecting}
        onChange={(e) => setHost(e.target.value)}
        placeholder="Host (e.g. 192.168.1.10 or files.example.com)"
        className="h-[26px] px-2 rounded border flex-1 min-w-[140px] font-mono-code text-[12px] disabled:opacity-60"
        style={{
          backgroundColor: 'var(--bg-canvas)',
          borderColor: 'var(--border-subtle)',
          color: 'var(--text-primary)',
        }}
      />

      <input
        type="number"
        value={port}
        disabled={isConnected || connecting}
        onChange={(e) => {
          setPort(Number(e.target.value));
          setPortTouched(true);
        }}
        placeholder="Port"
        className="h-[26px] w-[64px] px-2 rounded border font-mono-code text-[12px] tabular-nums shrink-0 disabled:opacity-60"
        style={{
          backgroundColor: 'var(--bg-canvas)',
          borderColor: 'var(--border-subtle)',
          color: 'var(--text-primary)',
        }}
      />

      <input
        type="text"
        value={username}
        disabled={isConnected || connecting}
        onChange={(e) => setUsername(e.target.value)}
        placeholder="Username"
        className="h-[26px] w-[120px] px-2 rounded border text-[12px] shrink-0 disabled:opacity-60"
        style={{
          backgroundColor: 'var(--bg-canvas)',
          borderColor: 'var(--border-subtle)',
          color: 'var(--text-primary)',
        }}
      />

      {(protocol === 'sftp' || protocol === 'ssh') && (
        <button
          type="button"
          disabled={isConnected || connecting}
          onClick={() => setAuthType(authType === 'password' ? 'key' : 'password')}
          title={authType === 'key' ? 'Switch to Password auth' : 'Switch to SSH Private Key auth'}
          className="h-[26px] px-2 rounded border text-[11px] flex items-center gap-1 shrink-0 disabled:opacity-60"
          style={{
            backgroundColor: authType === 'key' ? 'var(--accent-subtle)' : 'var(--bg-subtle)',
            borderColor: authType === 'key' ? 'var(--accent)' : 'var(--border-subtle)',
            color: authType === 'key' ? 'var(--accent)' : 'var(--text-secondary)',
          }}
        >
          <KeyRound size={12} />
          <span>{authType === 'key' ? 'Key' : 'Pass'}</span>
        </button>
      )}

      {authType === 'key' && (protocol === 'sftp' || protocol === 'ssh') ? (
        <button
          type="button"
          disabled={isConnected || connecting}
          onClick={async () => {
            const p = await onPickKeyFile();
            if (p) setPrivateKeyPath(p);
          }}
          className="h-[26px] w-[150px] px-2 rounded border text-left truncate font-mono-code text-[11px] shrink-0 disabled:opacity-60"
          style={{
            backgroundColor: 'var(--bg-canvas)',
            borderColor: 'var(--border-subtle)',
            color: privateKeyPath ? 'var(--text-primary)' : 'var(--text-muted)',
          }}
          title={privateKeyPath || 'Choose SSH private key'}
        >
          {privateKeyPath ? privateKeyPath.split(/[\\/]/).pop() : 'Select key file...'}
        </button>
      ) : (
        <div className="relative w-[135px] shrink-0">
          <input
            type={showPass ? 'text' : 'password'}
            value={password}
            disabled={isConnected || connecting}
            onChange={(e) => setPassword(e.target.value)}
            placeholder="Password"
            className="h-[26px] w-full pl-2 pr-7 rounded border text-[12px] disabled:opacity-60"
            style={{
              backgroundColor: 'var(--bg-canvas)',
              borderColor: 'var(--border-subtle)',
              color: 'var(--text-primary)',
            }}
          />
          <button
            type="button"
            disabled={isConnected || connecting}
            onClick={() => setShowPass(!showPass)}
            className="absolute right-1.5 top-1/2 -translate-y-1/2 opacity-60 hover:opacity-100 disabled:opacity-30"
            style={{ color: 'var(--text-secondary)' }}
            tabIndex={-1}
          >
            {showPass ? <EyeOff size={12} /> : <Eye size={12} />}
          </button>
        </div>
      )}

      {isConnected ? (
        <button
          type="button"
          onClick={onDisconnect}
          title="Disconnect Active Tab"
          className="h-[26px] px-3 rounded border text-[12px] font-medium flex items-center gap-1.5 shrink-0 transition-colors cursor-pointer"
          style={{
            backgroundColor: 'var(--danger-subtle)',
            borderColor: 'var(--danger)',
            color: 'var(--danger)',
          }}
        >
          <Unplug size={13} />
          <span>Disconnect</span>
        </button>
      ) : (
        <button
          type="submit"
          disabled={connecting || !host.trim()}
          className="h-[26px] px-3 rounded text-[12px] font-medium text-white flex items-center gap-1.5 shrink-0 disabled:opacity-50 transition-colors cursor-pointer"
          style={{ backgroundColor: 'var(--accent)' }}
        >
          {connecting ? <Loader2 size={13} className="animate-spin" /> : <Plug size={13} />}
          <span>{connecting ? 'Connecting' : 'Connect'}</span>
        </button>
      )}

      <button
        type="button"
        onClick={() => onSaveAsSite(buildRequest())}
        title="Save Connection to Site Manager"
        className="h-[26px] w-[26px] rounded border flex items-center justify-center shrink-0 cursor-pointer"
        style={{
          backgroundColor: 'var(--bg-subtle)',
          borderColor: 'var(--border-subtle)',
          color: 'var(--text-secondary)',
        }}
      >
        <BookmarkPlus size={13} />
      </button>
    </form>
  );
};
