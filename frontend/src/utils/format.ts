export function formatBytes(bytes: number): string {
  if (!Number.isFinite(bytes) || bytes < 0) return '0 B';
  if (bytes === 0) return '0 B';
  const units = ['B', 'KB', 'MB', 'GB', 'TB'];
  const idx = Math.min(units.length - 1, Math.floor(Math.log(bytes) / Math.log(1024)));
  const val = bytes / Math.pow(1024, idx);
  return `${val >= 10 || idx === 0 ? val.toFixed(0) : val.toFixed(1)} ${units[idx]}`;
}

export function formatSpeed(bps: number): string {
  if (!Number.isFinite(bps) || bps <= 0) return '—';
  return `${formatBytes(bps)}/s`;
}

export function formatEta(seconds: number): string {
  if (!Number.isFinite(seconds) || seconds <= 0) return '—';
  if (seconds < 60) return `${Math.round(seconds)}s`;
  const m = Math.floor(seconds / 60);
  const s = Math.round(seconds % 60);
  if (m < 60) return `${m}m ${s}s`;
  const h = Math.floor(m / 60);
  return `${h}h ${m % 60}m`;
}

export function formatDate(iso: string): string {
  if (!iso) return '—';
  const d = new Date(iso);
  if (Number.isNaN(d.getTime())) return iso;
  const yyyy = d.getFullYear();
  const mm = String(d.getMonth() + 1).padStart(2, '0');
  const dd = String(d.getDate()).padStart(2, '0');
  const hh = String(d.getHours()).padStart(2, '0');
  const mi = String(d.getMinutes()).padStart(2, '0');
  return `${yyyy}-${mm}-${dd} ${hh}:${mi}`;
}

export function joinPosix(base: string, name: string): string {
  if (!base || base === '/') return `/${name.replace(/^\/+/, '')}`;
  return `${base.replace(/\/+$/, '')}/${name.replace(/^\/+/, '')}`;
}

export function dirnamePosix(p: string): string {
  if (!p || p === '/') return '/';
  const cleaned = p.replace(/\/+$/, '');
  const idx = cleaned.lastIndexOf('/');
  if (idx <= 0) return '/';
  return cleaned.slice(0, idx);
}

export function joinWin(base: string, name: string): string {
  if (!base) return name;
  const trimmed = base.endsWith('\\') || base.endsWith('/') ? base.slice(0, -1) : base;
  return `${trimmed}\\${name}`;
}

export function dirnameWin(p: string): string {
  if (!p) return 'C:\\';
  const normalized = p.replace(/\//g, '\\').replace(/\\+$/, '');
  if (/^[A-Za-z]:$/.test(normalized)) {
    return `${normalized}\\`;
  }
  const idx = normalized.lastIndexOf('\\');
  if (idx < 0) return normalized;
  if (idx === 2 && normalized[1] === ':') {
    return normalized.slice(0, 3);
  }
  return normalized.slice(0, idx);
}

export function splitBreadcrumbsPosix(p: string): { label: string; path: string }[] {
  const clean = p && p.startsWith('/') ? p : `/${p || ''}`;
  const parts = clean.split('/').filter(Boolean);
  const crumbs = [{ label: '/', path: '/' }];
  let acc = '';
  for (const part of parts) {
    acc += `/${part}`;
    crumbs.push({ label: part, path: acc });
  }
  return crumbs;
}

export function splitBreadcrumbsWin(p: string): { label: string; path: string }[] {
  const norm = (p || 'C:\\').replace(/\//g, '\\');
  const driveMatch = norm.match(/^([A-Za-z]:\\)(.*)$/);
  if (!driveMatch) {
    return [{ label: norm, path: norm }];
  }
  const root = driveMatch[1];
  const rest = driveMatch[2].split('\\').filter(Boolean);
  const crumbs = [{ label: root.slice(0, 2), path: root }];
  let acc = root;
  for (const seg of rest) {
    acc = acc.endsWith('\\') ? `${acc}${seg}` : `${acc}\\${seg}`;
    crumbs.push({ label: seg, path: acc });
  }
  return crumbs;
}

export function defaultPortForProtocol(protocol: string): number {
  switch (protocol) {
    case 'sftp':
    case 'ssh':
      return 22;
    case 'ftps_implicit':
      return 990;
    default:
      return 21;
  }
}

export function protocolShortLabel(protocol: string): string {
  switch (protocol) {
    case 'sftp':
      return 'SFTP';
    case 'ssh':
      return 'SSH';
    case 'ftps_explicit':
      return 'FTPS';
    case 'ftps_implicit':
      return 'FTPS-I';
    case 'ftp':
      return 'FTP';
    default:
      return protocol ? protocol.toUpperCase() : 'NEW';
  }
}

const TEXT_EXTENSIONS = new Set([
  'txt', 'md', 'markdown', 'json', 'jsonc', 'yaml', 'yml', 'toml', 'ini', 'cfg', 'conf', 'env',
  'xml', 'html', 'htm', 'css', 'scss', 'less', 'js', 'jsx', 'mjs', 'cjs', 'ts', 'tsx',
  'go', 'rs', 'py', 'rb', 'php', 'java', 'c', 'h', 'cpp', 'hpp', 'cs', 'sh', 'bash', 'zsh',
  'ps1', 'bat', 'cmd', 'sql', 'log', 'csv', 'tsv', 'gitignore', 'htaccess', 'dockerfile', 'makefile',
]);

export function isTextEditable(fileName: string, size: number): boolean {
  if (size > 2 * 1024 * 1024) return false;
  const lower = fileName.toLowerCase();
  if (TEXT_EXTENSIONS.has(lower) || lower.startsWith('.env') || lower.startsWith('.ht')) {
    return true;
  }
  const dot = lower.lastIndexOf('.');
  if (dot < 0) {
    // Extensionless files like Dockerfile, Makefile, README, LICENSE
    return size < 256 * 1024;
  }
  const ext = lower.slice(dot + 1);
  return TEXT_EXTENSIONS.has(ext);
}
