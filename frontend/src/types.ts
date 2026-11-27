export interface LogEntry {
  id: string;
  timestamp: string;
  sessionId: string;
  level: 'INFO' | 'CMD' | 'RESP' | 'WARN' | 'ERR' | string;
  message: string;
}

export interface ConflictRequest {
  conflictId: string;
  jobId: string;
  direction: 'upload' | 'download' | string;
  fileName: string;
  localPath: string;
  remotePath: string;
  sourceSize: number;
  sourceModTime: string;
  destSize: number;
  destModTime: string;
}

export interface HostKeyVerifyRequest {
  requestId: string;
  host: string;
  port: number;
  keyType: string;
  fingerprint: string;
  status: 'unknown' | 'mismatch' | string;
  oldFingerprint: string;
}

export interface FileDropEvent {
  x: number;
  y: number;
  paths: string[];
}

export interface TerminalDataEvent {
  sessionId: string;
  dataB64: string;
}

export interface TerminalClosedEvent {
  sessionId: string;
  reason: string;
}

export interface UpdateProgressEvent {
  stage: string;
  percent: number;
  downloadedBytes: number;
  totalBytes: number;
  message: string;
}

export interface ToastItem {
  id: string;
  type: 'info' | 'success' | 'warning' | 'error';
  message: string;
}

export type CompareStatus =
  | 'same'
  | 'only_local'
  | 'only_remote'
  | 'newer'
  | 'older'
  | 'size_diff';

export type SortField = 'name' | 'size' | 'modTime' | 'permissions';
export type SortDirection = 'asc' | 'desc';

export interface EditorTarget {
  mode: 'remote' | 'local';
  sessionId?: string;
  path: string;
  name: string;
  size: number;
}
