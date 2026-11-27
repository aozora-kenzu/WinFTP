import React, { useState } from 'react';
import { ShieldAlert, ShieldCheck } from 'lucide-react';
import { HostKeyVerifyRequest } from '../types';

interface HostKeyModalProps {
  request: HostKeyVerifyRequest;
  onResolve: (trust: boolean, remember: boolean) => void;
}

export const HostKeyModal: React.FC<HostKeyModalProps> = ({ request, onResolve }) => {
  const [remember, setRemember] = useState(true);
  const isMismatch = request.status === 'mismatch';

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/55 p-4">
      <div
        className="w-full max-w-md rounded-lg border overflow-hidden"
        style={{
          backgroundColor: 'var(--bg-surface)',
          borderColor: isMismatch ? 'var(--danger)' : 'var(--border-strong)',
          boxShadow: 'var(--shadow-modal)',
        }}
      >
        <div
          className="h-10 px-4 border-b flex items-center gap-2"
          style={{
            backgroundColor: isMismatch ? 'var(--danger-subtle)' : 'var(--bg-subtle)',
            borderColor: 'var(--border-subtle)',
          }}
        >
          {isMismatch ? (
            <ShieldAlert size={16} style={{ color: 'var(--danger)' }} />
          ) : (
            <ShieldCheck size={16} style={{ color: 'var(--accent)' }} />
          )}
          <span className="text-[13px] font-semibold">
            {isMismatch ? 'WARNING: SSH Host Key Changed!' : 'Verify SFTP Server Host Key'}
          </span>
        </div>

        <div className="p-4 space-y-3 text-[12px]">
          <p style={{ color: 'var(--text-secondary)' }}>
            {isMismatch
              ? `The host key presented by ${request.host}:${request.port} differs from the previously trusted key. Only proceed if you know the server was reinstalled or rotated its key.`
              : `First time connecting to ${request.host}:${request.port}. Verify the server fingerprint before trusting this connection.`}
          </p>

          <div
            className="p-3 rounded border space-y-1.5 font-mono-code text-[11px]"
            style={{ backgroundColor: 'var(--bg-canvas)', borderColor: 'var(--border-subtle)' }}
          >
            <div>
              <span style={{ color: 'var(--text-muted)' }}>Algorithm: </span>
              <span>{request.keyType}</span>
            </div>
            <div className="break-all select-text">
              <span style={{ color: 'var(--text-muted)' }}>Fingerprint: </span>
              <span>{request.fingerprint}</span>
            </div>
            {isMismatch && request.oldFingerprint && (
              <div className="break-all select-text" style={{ color: 'var(--danger)' }}>
                <span>Previous: </span>
                <span>{request.oldFingerprint}</span>
              </div>
            )}
          </div>

          <label className="flex items-center gap-2 cursor-pointer">
            <input
              type="checkbox"
              checked={remember}
              onChange={(e) => setRemember(e.target.checked)}
            />
            <span>Trust and save this host key to portable known_hosts.json</span>
          </label>
        </div>

        <div
          className="px-4 py-2.5 border-t flex items-center justify-end gap-2"
          style={{ backgroundColor: 'var(--bg-subtle)', borderColor: 'var(--border-subtle)' }}
        >
          <button
            type="button"
            onClick={() => onResolve(false, false)}
            className="h-7 px-3 rounded border text-[12px] cursor-pointer"
            style={{ backgroundColor: 'var(--bg-surface)', borderColor: 'var(--border-subtle)' }}
          >
            Reject & Cancel
          </button>
          <button
            type="button"
            onClick={() => onResolve(true, remember)}
            className="h-7 px-4 rounded text-[12px] font-medium text-white cursor-pointer"
            style={{ backgroundColor: isMismatch ? 'var(--danger)' : 'var(--accent)' }}
          >
            Trust & Connect
          </button>
        </div>
      </div>
    </div>
  );
};
