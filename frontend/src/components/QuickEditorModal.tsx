import React, { useEffect, useMemo, useRef, useState } from 'react';
import { Save, X, WrapText, Loader2, Check } from 'lucide-react';
import { EditorTarget } from '../types';
import { formatBytes } from '../utils/format';
import { tokenizeLine } from '../utils/highlight';

interface QuickEditorModalProps {
  target: EditorTarget;
  initialContent: string;
  wordWrapDefault: boolean;
  tabSize: number;
  onSave: (content: string) => Promise<void>;
  onClose: () => void;
}

export const QuickEditorModal: React.FC<QuickEditorModalProps> = ({
  target,
  initialContent,
  wordWrapDefault,
  tabSize,
  onSave,
  onClose,
}) => {
  const [content, setContent] = useState(initialContent);
  const [savedContent, setSavedContent] = useState(initialContent);
  const [wordWrap, setWordWrap] = useState(wordWrapDefault);
  const [saving, setSaving] = useState(false);
  const [justSaved, setJustSaved] = useState(false);
  const [confirmDiscard, setConfirmDiscard] = useState(false);

  const textareaRef = useRef<HTMLTextAreaElement>(null);
  const overlayRef = useRef<HTMLPreElement>(null);
  const lineNumsRef = useRef<HTMLDivElement>(null);

  const dirty = content !== savedContent;
  const ext = useMemo(() => {
    const dot = target.name.lastIndexOf('.');
    return dot >= 0 ? target.name.slice(dot + 1).toLowerCase() : '';
  }, [target.name]);

  const lines = useMemo(() => content.split('\n'), [content]);

  const handleSave = async () => {
    if (saving) return;
    setSaving(true);
    try {
      await onSave(content);
      setSavedContent(content);
      setJustSaved(true);
      setTimeout(() => setJustSaved(false), 1800);
    } finally {
      setSaving(false);
    }
  };

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 's') {
        e.preventDefault();
        void handleSave();
      } else if (e.key === 'Escape') {
        e.preventDefault();
        if (dirty) {
          setConfirmDiscard(true);
        } else {
          onClose();
        }
      }
    };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, [content, savedContent, saving, dirty]);

  const syncScroll = () => {
    if (!textareaRef.current) return;
    const { scrollTop, scrollLeft } = textareaRef.current;
    if (overlayRef.current) {
      overlayRef.current.scrollTop = scrollTop;
      overlayRef.current.scrollLeft = scrollLeft;
    }
    if (lineNumsRef.current) {
      lineNumsRef.current.scrollTop = scrollTop;
    }
  };

  const handleEditorKeyDown = (e: React.KeyboardEvent<HTMLTextAreaElement>) => {
    if (e.key === 'Tab') {
      e.preventDefault();
      const el = e.currentTarget;
      const start = el.selectionStart;
      const end = el.selectionEnd;
      const spaces = ' '.repeat(tabSize);
      const next = content.slice(0, start) + spaces + content.slice(end);
      setContent(next);
      requestAnimationFrame(() => {
        el.selectionStart = el.selectionEnd = start + spaces.length;
      });
    }
  };

  const tokenColor = (kind: string) => {
    switch (kind) {
      case 'comment':
        return 'var(--text-muted)';
      case 'string':
        return 'var(--success)';
      case 'keyword':
        return 'var(--accent)';
      case 'number':
        return 'var(--warning)';
      case 'key':
        return '#9b6bff';
      default:
        return 'var(--text-primary)';
    }
  };

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/50 p-4">
      <div
        className="w-full max-w-4xl h-[82vh] rounded-lg border flex flex-col overflow-hidden"
        style={{
          backgroundColor: 'var(--bg-surface)',
          borderColor: 'var(--border-strong)',
          boxShadow: 'var(--shadow-modal)',
        }}
      >
        {/* Header */}
        <div
          className="h-10 px-3 border-b flex items-center justify-between shrink-0"
          style={{ backgroundColor: 'var(--bg-subtle)', borderColor: 'var(--border-subtle)' }}
        >
          <div className="flex items-center gap-2 min-w-0">
            <span
              className="font-mono-code text-[10px] px-1.5 py-0.5 rounded uppercase"
              style={{ backgroundColor: 'var(--accent-subtle)', color: 'var(--accent)' }}
            >
              {target.mode}
            </span>
            <span className="font-mono-code text-[12px] font-semibold truncate">{target.path}</span>
            <span className="font-mono-code text-[11px] shrink-0" style={{ color: 'var(--text-muted)' }}>
              {formatBytes(content.length)}
            </span>
            {dirty && (
              <span
                className="text-[10px] px-1.5 py-0.5 rounded font-medium"
                style={{ backgroundColor: 'var(--warning-subtle)', color: 'var(--warning)' }}
              >
                Unsaved
              </span>
            )}
          </div>

          <div className="flex items-center gap-1.5 shrink-0">
            <button
              type="button"
              onClick={() => setWordWrap(!wordWrap)}
              title="Toggle Word Wrap"
              className="h-7 px-2 rounded border text-[11px] flex items-center gap-1 cursor-pointer"
              style={{
                backgroundColor: wordWrap ? 'var(--accent-subtle)' : 'var(--bg-surface)',
                borderColor: wordWrap ? 'var(--accent)' : 'var(--border-subtle)',
                color: wordWrap ? 'var(--accent)' : 'var(--text-secondary)',
              }}
            >
              <WrapText size={12} />
              <span>Wrap</span>
            </button>

            <button
              type="button"
              onClick={handleSave}
              disabled={saving}
              className="h-7 px-3 rounded text-[12px] font-medium text-white flex items-center gap-1.5 cursor-pointer disabled:opacity-60"
              style={{ backgroundColor: 'var(--accent)' }}
            >
              {saving ? (
                <Loader2 size={13} className="animate-spin" />
              ) : justSaved ? (
                <Check size={13} />
              ) : (
                <Save size={13} />
              )}
              <span>{saving ? 'Saving...' : justSaved ? 'Saved' : target.mode === 'remote' ? 'Save & Upload' : 'Save'}</span>
            </button>

            <button
              type="button"
              onClick={() => (dirty ? setConfirmDiscard(true) : onClose())}
              className="h-7 w-7 rounded flex items-center justify-center hover:bg-black/10 dark:hover:bg-white/10"
              style={{ color: 'var(--text-secondary)' }}
            >
              <X size={15} />
            </button>
          </div>
        </div>

        {/* Unsaved Warning Banner */}
        {confirmDiscard && (
          <div
            className="px-3 py-2 border-b flex items-center justify-between text-[12px] shrink-0"
            style={{ backgroundColor: 'var(--warning-subtle)', borderColor: 'var(--border-subtle)' }}
          >
            <span className="font-medium" style={{ color: 'var(--warning)' }}>
              You have unsaved changes. Discard and close?
            </span>
            <div className="flex items-center gap-2">
              <button
                type="button"
                onClick={() => setConfirmDiscard(false)}
                className="h-6 px-2.5 rounded border text-[11px]"
                style={{ backgroundColor: 'var(--bg-surface)', borderColor: 'var(--border-subtle)' }}
              >
                Keep Editing
              </button>
              <button
                type="button"
                onClick={onClose}
                className="h-6 px-2.5 rounded text-[11px] font-medium text-white"
                style={{ backgroundColor: 'var(--danger)' }}
              >
                Discard
              </button>
            </div>
          </div>
        )}

        {/* Code Editor Body */}
        <div className="flex-1 flex min-h-0 relative overflow-hidden" style={{ backgroundColor: 'var(--bg-canvas)' }}>
          {/* Line Numbers */}
          <div
            ref={lineNumsRef}
            className="w-12 py-3 pr-2 text-right font-mono-code text-[12px] leading-[1.6] overflow-hidden border-r shrink-0 select-none"
            style={{
              backgroundColor: 'var(--bg-subtle)',
              borderColor: 'var(--border-subtle)',
              color: 'var(--text-muted)',
            }}
          >
            {lines.map((_, i) => (
              <div key={i}>{i + 1}</div>
            ))}
          </div>

          {/* Highlighted layer + transparent textarea */}
          <div className="flex-1 relative min-w-0 overflow-hidden">
            <pre
              ref={overlayRef}
              aria-hidden="true"
              className={`absolute inset-0 m-0 p-3 font-mono-code text-[12px] leading-[1.6] pointer-events-none overflow-hidden ${
                wordWrap ? 'whitespace-pre-wrap break-words' : 'whitespace-pre'
              }`}
            >
              {lines.map((ln, idx) => (
                <div key={idx}>
                  {tokenizeLine(ln, ext).map((tok, tIdx) => (
                    <span key={tIdx} style={{ color: tokenColor(tok.kind) }}>
                      {tok.text}
                    </span>
                  ))}
                  {ln === '' ? '\u00A0' : null}
                </div>
              ))}
            </pre>

            <textarea
              ref={textareaRef}
              value={content}
              onChange={(e) => setContent(e.target.value)}
              onScroll={syncScroll}
              onKeyDown={handleEditorKeyDown}
              spellCheck={false}
              wrap={wordWrap ? 'soft' : 'off'}
              className={`absolute inset-0 w-full h-full m-0 p-3 font-mono-code text-[12px] leading-[1.6] bg-transparent text-transparent resize-none outline-none border-none select-text ${
                wordWrap ? 'whitespace-pre-wrap break-words' : 'whitespace-pre overflow-x-auto'
              }`}
              style={{ caretColor: 'var(--text-primary)' }}
            />
          </div>
        </div>

        {/* Footer */}
        <div
          className="h-7 px-3 border-t flex items-center justify-between text-[11px] font-mono-code shrink-0"
          style={{ backgroundColor: 'var(--bg-subtle)', borderColor: 'var(--border-subtle)', color: 'var(--text-muted)' }}
        >
          <span>{lines.length} lines · UTF-8</span>
          <span>Ctrl+S to {target.mode === 'remote' ? 'Save & Auto-Upload' : 'Save'} · Esc to Close</span>
        </div>
      </div>
    </div>
  );
};
