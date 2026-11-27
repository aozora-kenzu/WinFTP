export interface HighlightToken {
  text: string;
  kind: 'plain' | 'comment' | 'string' | 'keyword' | 'number' | 'key';
}

const KEYWORDS = new Set([
  'const', 'let', 'var', 'function', 'return', 'if', 'else', 'for', 'while', 'switch', 'case',
  'break', 'continue', 'import', 'export', 'from', 'default', 'type', 'interface', 'class',
  'extends', 'implements', 'async', 'await', 'try', 'catch', 'throw', 'new', 'true', 'false',
  'null', 'undefined', 'package', 'func', 'struct', 'defer', 'go', 'select', 'chan', 'range',
  'def', 'elif', 'pass', 'lambda', 'with', 'as', 'in', 'not', 'and', 'or', 'SELECT', 'FROM',
  'WHERE', 'INSERT', 'UPDATE', 'DELETE', 'CREATE', 'TABLE', 'JOIN', 'ON', 'ORDER', 'BY',
]);

const TOKEN_RE = /(\/\/.*$|#.*$|"(?:\\.|[^"\\])*"|'(?:\\.|[^'\\])*'|`(?:\\.|[^`\\])*`|\b\d+(?:\.\d+)?\b|\b[A-Za-z_][A-Za-z0-9_]*\b)/gm;

export function tokenizeLine(line: string, ext: string): HighlightToken[] {
  const isIniOrEnv = ext === 'env' || ext === 'ini' || ext === 'conf' || ext === 'cfg';
  if (isIniOrEnv) {
    const trimmed = line.trimStart();
    if (trimmed.startsWith('#') || trimmed.startsWith(';')) {
      return [{ text: line, kind: 'comment' }];
    }
    const eq = line.indexOf('=');
    if (eq > 0) {
      return [
        { text: line.slice(0, eq), kind: 'key' },
        { text: '=', kind: 'plain' },
        { text: line.slice(eq + 1), kind: 'string' },
      ];
    }
  }

  const tokens: HighlightToken[] = [];
  let lastIndex = 0;
  TOKEN_RE.lastIndex = 0;

  let m: RegExpExecArray | null;
  while ((m = TOKEN_RE.exec(line)) !== null) {
    if (m.index > lastIndex) {
      tokens.push({ text: line.slice(lastIndex, m.index), kind: 'plain' });
    }
    const word = m[0];
    if (word.startsWith('//') || word.startsWith('#')) {
      tokens.push({ text: word, kind: 'comment' });
    } else if (word.startsWith('"') || word.startsWith("'") || word.startsWith('`')) {
      const rest = line.slice(TOKEN_RE.lastIndex);
      if (ext === 'json' && /^\s*:/.test(rest)) {
        tokens.push({ text: word, kind: 'key' });
      } else {
        tokens.push({ text: word, kind: 'string' });
      }
    } else if (/^\d/.test(word)) {
      tokens.push({ text: word, kind: 'number' });
    } else if (KEYWORDS.has(word)) {
      tokens.push({ text: word, kind: 'keyword' });
    } else {
      tokens.push({ text: word, kind: 'plain' });
    }
    lastIndex = TOKEN_RE.lastIndex;
  }

  if (lastIndex < line.length) {
    tokens.push({ text: line.slice(lastIndex), kind: 'plain' });
  }
  if (tokens.length === 0) {
    tokens.push({ text: '', kind: 'plain' });
  }
  return tokens;
}
