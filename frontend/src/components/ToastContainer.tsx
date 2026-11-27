import React from 'react';
import { X, CheckCircle2, AlertCircle, Info, AlertTriangle } from 'lucide-react';
import { ToastItem } from '../types';

interface ToastContainerProps {
  toasts: ToastItem[];
  onDismiss: (id: string) => void;
}

export const ToastContainer: React.FC<ToastContainerProps> = ({ toasts, onDismiss }) => {
  if (toasts.length === 0) return null;

  const iconFor = (t: ToastItem['type']) => {
    switch (t) {
      case 'success':
        return <CheckCircle2 size={14} style={{ color: 'var(--success)' }} />;
      case 'error':
        return <AlertCircle size={14} style={{ color: 'var(--danger)' }} />;
      case 'warning':
        return <AlertTriangle size={14} style={{ color: 'var(--warning)' }} />;
      default:
        return <Info size={14} style={{ color: 'var(--accent)' }} />;
    }
  };

  return (
    <div className="fixed bottom-9 right-3 z-50 flex flex-col gap-1.5 max-w-sm pointer-events-none">
      {toasts.map((t) => (
        <div
          key={t.id}
          className="pointer-events-auto flex items-center gap-2 px-3 py-2 rounded-md border text-[12px]"
          style={{
            backgroundColor: 'var(--bg-surface)',
            borderColor: 'var(--border-strong)',
            boxShadow: 'var(--shadow-modal)',
            color: 'var(--text-primary)',
          }}
        >
          <span className="shrink-0">{iconFor(t.type)}</span>
          <span className="flex-1 break-words">{t.message}</span>
          <button
            type="button"
            onClick={() => onDismiss(t.id)}
            className="opacity-60 hover:opacity-100 shrink-0"
          >
            <X size={12} />
          </button>
        </div>
      ))}
    </div>
  );
};
