import React, { useState } from 'react';
import { Lock, X } from 'lucide-react';

interface VaultUnlockModalProps {
  onUnlock: (password: string) => Promise<void>;
  onClose?: () => void;
}

export const VaultUnlockModal: React.FC<VaultUnlockModalProps> = ({ onUnlock, onClose }) => {
  const [password, setPassword] = useState('');
  const [error, setError] = useState('');
  const [loading, setLoading] = useState(false);

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!password) return;
    setLoading(true);
    setError('');
    try {
      await onUnlock(password);
    } catch (err) {
      setError(String(err));
    } finally {
      setLoading(false);
    }
  };

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/55 p-4">
      <form
        onSubmit={handleSubmit}
        className="w-full max-w-sm rounded-lg border overflow-hidden"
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
          <span className="text-[13px] font-semibold flex items-center gap-1.5">
            <Lock size={14} style={{ color: 'var(--accent)' }} />
            Unlock Portable Vault
          </span>
          {onClose && (
            <button type="button" onClick={onClose} style={{ color: 'var(--text-secondary)' }}>
              <X size={15} />
            </button>
          )}
        </div>

        <div className="p-4 space-y-3 text-[12px]">
          <p style={{ color: 'var(--text-secondary)' }}>
            Enter your Master Password to decrypt saved server profiles and credentials.
          </p>
          <input
            autoFocus
            type="password"
            value={password}
            onChange={(e) => setPassword(e.target.value)}
            placeholder="Master Password"
            className="w-full h-8 px-2.5 rounded border"
            style={{ backgroundColor: 'var(--bg-canvas)', borderColor: 'var(--border-subtle)' }}
          />
          {error && (
            <div className="text-[11px]" style={{ color: 'var(--danger)' }}>
              {error}
            </div>
          )}
        </div>

        <div
          className="px-4 py-2.5 border-t flex justify-end gap-2"
          style={{ backgroundColor: 'var(--bg-subtle)', borderColor: 'var(--border-subtle)' }}
        >
          {onClose && (
            <button
              type="button"
              onClick={onClose}
              className="h-7 px-3 rounded border text-[12px]"
              style={{ backgroundColor: 'var(--bg-surface)', borderColor: 'var(--border-subtle)' }}
            >
              Later
            </button>
          )}
          <button
            type="submit"
            disabled={loading || !password}
            className="h-7 px-4 rounded text-[12px] font-medium text-white cursor-pointer disabled:opacity-50"
            style={{ backgroundColor: 'var(--accent)' }}
          >
            {loading ? 'Decrypting...' : 'Unlock'}
          </button>
        </div>
      </form>
    </div>
  );
};
