import { protocol } from '../../wailsjs/go/models';
import { CompareStatus } from '../types';

export interface CompareMaps {
  local: Map<string, CompareStatus>;
  remote: Map<string, CompareStatus>;
}

/**
 * Compares file lists in the active Local and Remote folders by name, size, and modified timestamp.
 */
export function computeDirectoryCompare(
  localEntries: protocol.FileEntry[],
  remoteEntries: protocol.FileEntry[],
): CompareMaps {
  const localMap = new Map<string, CompareStatus>();
  const remoteMap = new Map<string, CompareStatus>();

  const localByName = new Map<string, protocol.FileEntry>();
  for (const e of localEntries) {
    localByName.set(e.name, e);
  }
  const remoteByName = new Map<string, protocol.FileEntry>();
  for (const e of remoteEntries) {
    remoteByName.set(e.name, e);
  }

  for (const le of localEntries) {
    const re = remoteByName.get(le.name);
    if (!re) {
      localMap.set(le.name, 'only_local');
      continue;
    }
    if (le.isDir && re.isDir) {
      localMap.set(le.name, 'same');
      remoteMap.set(re.name, 'same');
      continue;
    }
    if (le.size !== re.size) {
      localMap.set(le.name, 'size_diff');
      remoteMap.set(re.name, 'size_diff');
      continue;
    }
    // 2-second tolerance for FTP/filesystem timestamp rounding
    const diff = le.modTimeMs - re.modTimeMs;
    if (Math.abs(diff) <= 2000) {
      localMap.set(le.name, 'same');
      remoteMap.set(re.name, 'same');
    } else if (diff > 0) {
      localMap.set(le.name, 'newer');
      remoteMap.set(re.name, 'older');
    } else {
      localMap.set(le.name, 'older');
      remoteMap.set(re.name, 'newer');
    }
  }

  for (const re of remoteEntries) {
    if (!localByName.has(re.name)) {
      remoteMap.set(re.name, 'only_remote');
    }
  }

  return { local: localMap, remote: remoteMap };
}
