export namespace localfs {
	
	export class DriveInfo {
	    path: string;
	    name: string;
	
	    static createFrom(source: any = {}) {
	        return new DriveInfo(source);
	    }
	
	    constructor(source: any = {}) {
	        if ('string' === typeof source) source = JSON.parse(source);
	        this.path = source["path"];
	        this.name = source["name"];
	    }
	}

}

export namespace main {
	
	export class ConnectRequest {
	    siteId: string;
	    name: string;
	    color: string;
	    protocol: string;
	    host: string;
	    port: number;
	    username: string;
	    password: string;
	    authType: string;
	    privateKeyPath: string;
	    passphrase: string;
	    remotePath: string;
	    allowInsecureTls: boolean;
	    passiveMode: boolean;
	    timeoutSec: number;
	
	    static createFrom(source: any = {}) {
	        return new ConnectRequest(source);
	    }
	
	    constructor(source: any = {}) {
	        if ('string' === typeof source) source = JSON.parse(source);
	        this.siteId = source["siteId"];
	        this.name = source["name"];
	        this.color = source["color"];
	        this.protocol = source["protocol"];
	        this.host = source["host"];
	        this.port = source["port"];
	        this.username = source["username"];
	        this.password = source["password"];
	        this.authType = source["authType"];
	        this.privateKeyPath = source["privateKeyPath"];
	        this.passphrase = source["passphrase"];
	        this.remotePath = source["remotePath"];
	        this.allowInsecureTls = source["allowInsecureTls"];
	        this.passiveMode = source["passiveMode"];
	        this.timeoutSec = source["timeoutSec"];
	    }
	}
	export class DeleteRemoteItem {
	    path: string;
	    isDir: boolean;
	
	    static createFrom(source: any = {}) {
	        return new DeleteRemoteItem(source);
	    }
	
	    constructor(source: any = {}) {
	        if ('string' === typeof source) source = JSON.parse(source);
	        this.path = source["path"];
	        this.isDir = source["isDir"];
	    }
	}

}

export namespace protocol {
	
	export class FileEntry {
	    name: string;
	    path: string;
	    size: number;
	    isDir: boolean;
	    isSymlink: boolean;
	    modTime: string;
	    modTimeMs: number;
	    permissions: string;
	    modeOctal: string;
	    owner: string;
	    group: string;
	    extension: string;
	
	    static createFrom(source: any = {}) {
	        return new FileEntry(source);
	    }
	
	    constructor(source: any = {}) {
	        if ('string' === typeof source) source = JSON.parse(source);
	        this.name = source["name"];
	        this.path = source["path"];
	        this.size = source["size"];
	        this.isDir = source["isDir"];
	        this.isSymlink = source["isSymlink"];
	        this.modTime = source["modTime"];
	        this.modTimeMs = source["modTimeMs"];
	        this.permissions = source["permissions"];
	        this.modeOctal = source["modeOctal"];
	        this.owner = source["owner"];
	        this.group = source["group"];
	        this.extension = source["extension"];
	    }
	}

}

export namespace session {
	
	export class SessionInfo {
	    id: string;
	    siteId: string;
	    label: string;
	    protocol: string;
	    host: string;
	    port: number;
	    username: string;
	    connected: boolean;
	    remoteCwd: string;
	    localCwd: string;
	    color: string;
	    lastError: string;
	
	    static createFrom(source: any = {}) {
	        return new SessionInfo(source);
	    }
	
	    constructor(source: any = {}) {
	        if ('string' === typeof source) source = JSON.parse(source);
	        this.id = source["id"];
	        this.siteId = source["siteId"];
	        this.label = source["label"];
	        this.protocol = source["protocol"];
	        this.host = source["host"];
	        this.port = source["port"];
	        this.username = source["username"];
	        this.connected = source["connected"];
	        this.remoteCwd = source["remoteCwd"];
	        this.localCwd = source["localCwd"];
	        this.color = source["color"];
	        this.lastError = source["lastError"];
	    }
	}

}

export namespace storage {
	
	export class AppSettings {
	    theme: string;
	    maxConcurrentTransfers: number;
	    defaultConflictAction: string;
	    showHiddenFiles: boolean;
	    defaultLayout: string;
	    editorTabSize: number;
	    editorWordWrap: boolean;
	    confirmDelete: boolean;
	    keepAliveSeconds: number;
	    autoCheckUpdates: boolean;
	
	    static createFrom(source: any = {}) {
	        return new AppSettings(source);
	    }
	
	    constructor(source: any = {}) {
	        if ('string' === typeof source) source = JSON.parse(source);
	        this.theme = source["theme"];
	        this.maxConcurrentTransfers = source["maxConcurrentTransfers"];
	        this.defaultConflictAction = source["defaultConflictAction"];
	        this.showHiddenFiles = source["showHiddenFiles"];
	        this.defaultLayout = source["defaultLayout"];
	        this.editorTabSize = source["editorTabSize"];
	        this.editorWordWrap = source["editorWordWrap"];
	        this.confirmDelete = source["confirmDelete"];
	        this.keepAliveSeconds = source["keepAliveSeconds"];
	        this.autoCheckUpdates = source["autoCheckUpdates"];
	    }
	}
	export class KnownHostEntry {
	    hostPort: string;
	    keyType: string;
	    fingerprint: string;
	    publicKeyB64: string;
	    addedAt: string;
	
	    static createFrom(source: any = {}) {
	        return new KnownHostEntry(source);
	    }
	
	    constructor(source: any = {}) {
	        if ('string' === typeof source) source = JSON.parse(source);
	        this.hostPort = source["hostPort"];
	        this.keyType = source["keyType"];
	        this.fingerprint = source["fingerprint"];
	        this.publicKeyB64 = source["publicKeyB64"];
	        this.addedAt = source["addedAt"];
	    }
	}
	export class SiteProfile {
	    id: string;
	    name: string;
	    group: string;
	    color: string;
	    protocol: string;
	    host: string;
	    port: number;
	    username: string;
	    password: string;
	    authType: string;
	    privateKeyPath: string;
	    passphrase: string;
	    remotePath: string;
	    localPath: string;
	    allowInsecureTls: boolean;
	    passiveMode: boolean;
	    timeoutSec: number;
	    createdAt: string;
	    updatedAt: string;
	    lastConnectedAt: string;
	
	    static createFrom(source: any = {}) {
	        return new SiteProfile(source);
	    }
	
	    constructor(source: any = {}) {
	        if ('string' === typeof source) source = JSON.parse(source);
	        this.id = source["id"];
	        this.name = source["name"];
	        this.group = source["group"];
	        this.color = source["color"];
	        this.protocol = source["protocol"];
	        this.host = source["host"];
	        this.port = source["port"];
	        this.username = source["username"];
	        this.password = source["password"];
	        this.authType = source["authType"];
	        this.privateKeyPath = source["privateKeyPath"];
	        this.passphrase = source["passphrase"];
	        this.remotePath = source["remotePath"];
	        this.localPath = source["localPath"];
	        this.allowInsecureTls = source["allowInsecureTls"];
	        this.passiveMode = source["passiveMode"];
	        this.timeoutSec = source["timeoutSec"];
	        this.createdAt = source["createdAt"];
	        this.updatedAt = source["updatedAt"];
	        this.lastConnectedAt = source["lastConnectedAt"];
	    }
	}
	export class VaultStatus {
	    locked: boolean;
	    masterPasswordEnabled: boolean;
	    dataDir: string;
	    isPortable: boolean;
	    siteCount: number;
	
	    static createFrom(source: any = {}) {
	        return new VaultStatus(source);
	    }
	
	    constructor(source: any = {}) {
	        if ('string' === typeof source) source = JSON.parse(source);
	        this.locked = source["locked"];
	        this.masterPasswordEnabled = source["masterPasswordEnabled"];
	        this.dataDir = source["dataDir"];
	        this.isPortable = source["isPortable"];
	        this.siteCount = source["siteCount"];
	    }
	}

}

export namespace transfer {
	
	export class TransferJob {
	    id: string;
	    batchId: string;
	    sessionId: string;
	    direction: string;
	    fileName: string;
	    localPath: string;
	    remotePath: string;
	    totalBytes: number;
	    transferredBytes: number;
	    speedBps: number;
	    etaSeconds: number;
	    status: string;
	    error: string;
	    createdAt: string;
	    updatedAt: string;
	
	    static createFrom(source: any = {}) {
	        return new TransferJob(source);
	    }
	
	    constructor(source: any = {}) {
	        if ('string' === typeof source) source = JSON.parse(source);
	        this.id = source["id"];
	        this.batchId = source["batchId"];
	        this.sessionId = source["sessionId"];
	        this.direction = source["direction"];
	        this.fileName = source["fileName"];
	        this.localPath = source["localPath"];
	        this.remotePath = source["remotePath"];
	        this.totalBytes = source["totalBytes"];
	        this.transferredBytes = source["transferredBytes"];
	        this.speedBps = source["speedBps"];
	        this.etaSeconds = source["etaSeconds"];
	        this.status = source["status"];
	        this.error = source["error"];
	        this.createdAt = source["createdAt"];
	        this.updatedAt = source["updatedAt"];
	    }
	}

}

export namespace updater {
	
	export class AppInfo {
	    version: string;
	    developer: string;
	    email: string;
	    website: string;
	    telegram: string;
	    githubRepo: string;
	    license: string;
	    builtWith: string;
	    appFolder: string;
	    dataFolder: string;
	
	    static createFrom(source: any = {}) {
	        return new AppInfo(source);
	    }
	
	    constructor(source: any = {}) {
	        if ('string' === typeof source) source = JSON.parse(source);
	        this.version = source["version"];
	        this.developer = source["developer"];
	        this.email = source["email"];
	        this.website = source["website"];
	        this.telegram = source["telegram"];
	        this.githubRepo = source["githubRepo"];
	        this.license = source["license"];
	        this.builtWith = source["builtWith"];
	        this.appFolder = source["appFolder"];
	        this.dataFolder = source["dataFolder"];
	    }
	}
	export class UpdateCheckResult {
	    currentVersion: string;
	    latestVersion: string;
	    updateAvailable: boolean;
	    releaseUrl: string;
	    releaseNotes: string;
	    assetName: string;
	    assetUrl: string;
	    assetSize: number;
	    publishedAt: string;
	    checkedAt: string;
	    status: string;
	    message: string;
	
	    static createFrom(source: any = {}) {
	        return new UpdateCheckResult(source);
	    }
	
	    constructor(source: any = {}) {
	        if ('string' === typeof source) source = JSON.parse(source);
	        this.currentVersion = source["currentVersion"];
	        this.latestVersion = source["latestVersion"];
	        this.updateAvailable = source["updateAvailable"];
	        this.releaseUrl = source["releaseUrl"];
	        this.releaseNotes = source["releaseNotes"];
	        this.assetName = source["assetName"];
	        this.assetUrl = source["assetUrl"];
	        this.assetSize = source["assetSize"];
	        this.publishedAt = source["publishedAt"];
	        this.checkedAt = source["checkedAt"];
	        this.status = source["status"];
	        this.message = source["message"];
	    }
	}

}

