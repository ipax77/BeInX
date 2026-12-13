export { acquireStorage, prepareRestore, stageRestore, incomingFile, setPhase, cancelRestore } from "./recovery.js";

// The only remaining IndexedDB access is for migration and user-approved cleanup.
const name = "BeInXDB";
async function openLegacy() {
    if (indexedDB.databases && !(await indexedDB.databases()).some(db => db.name === name)) return null;
    return new Promise((resolve, reject) => {
        const request = indexedDB.open(name);
        request.onupgradeneeded = () => {
            request.transaction.abort(); // Do not create a database on a fresh install.
            resolve(null);
        };
        request.onerror = () => reject(request.error);
        request.onsuccess = () => resolve(request.result);
    });
}

export async function legacyExists() {
    const db = await openLegacy();
    db?.close();
    return !!db;
}

export async function capacity(request) {
    const storage = navigator.storage;
    let persistent = null;
    let usage = null, quota = null;
    try {
        if (storage?.persisted && storage.persist) {
            persistent = await storage.persisted();
            if (request && !persistent) persistent = await storage.persist();
        }
    } catch { /* Private browsing can restrict persistence. */ }
    try {
        if (storage?.estimate) ({ usage, quota } = await storage.estimate());
    } catch { /* The write itself remains authoritative. */ }
    return { usage, quota, persistent };
}

// Each cursor transaction ends before calling .NET. Bound batches by bytes
// and rows, allowing one large attachment to travel on its own.
async function batch(db, table, after) {
    const parts = [];
    let last = after, size = 0;
    await new Promise((resolve, reject) => {
        const tx = db.transaction(table, "readonly");
        tx.onabort = () => reject(tx.error);
        tx.oncomplete = resolve;
        const request = tx.objectStore(table).openCursor(after == null ? null : IDBKeyRange.lowerBound(after, true));
        request.onsuccess = () => {
            const row = request.result;
            if (!row) return;
            last = row.key;
            const part = new Blob([JSON.stringify({ key: last, value: row.value })]);
            size += part.size;
            parts.push(part);
            if (parts.length < 128 && size < 1024 * 1024) row.continue();
        };
    });
    if (!parts.length) return null;
    const blob = new Blob(["[", ...parts.flatMap((part, i) => i ? [",", part] : [part]), "]"]);
    const hash = new Uint8Array(await crypto.subtle.digest("SHA-256", await blob.arrayBuffer()));
    return { blob, after, last, count: parts.length, hash: hash.join(".") };
}

let migration;
export async function scanLegacy(tables) {
    const db = await openLegacy();
    if (!db) throw Error("Missing legacy database");
    try {
        if (db.version !== 1 || db.objectStoreNames.length !== tables.length ||
            !tables.every(t => db.objectStoreNames.contains(t))) throw Error("Unsupported IndexedDB schema");
        const batches = [], counts = {};
        let bytes = 0;
        for (const table of tables) {
            counts[table] = 0;
            let after = null;
            while (true) {
                const next = await batch(db, table, after);
                if (!next) break;
                batches.push({ table, after, hash: next.hash });
                counts[table] += next.count;
                bytes += next.blob.size;
                after = next.last;
            }
        }
        if (migration && JSON.stringify(migration) !== JSON.stringify(batches))
            throw Error("Legacy data changed");
        migration = batches;
        return { counts, bytes, tables: batches.map(b => b.table) };
    } finally { db.close(); }
}

export async function readBatch(index) {
    const { table, after, hash } = migration[index];
    const db = await openLegacy();
    try {
        const result = await batch(db, table, after);
        if (result?.hash !== hash) throw Error("Legacy data changed");
        return result.blob;
    } finally { db?.close(); }
}
export function endMigration() { migration = null; }

export async function commitField() {
    // Blazor InputBase controls bind on change. Blur while the form is
    // still interactive and let delegated change handlers run before lock.
    document.activeElement?.blur?.();
    await new Promise(resolve => setTimeout(resolve, 0));
}

const warning = "beinx-draft-warning";
export function reloadLocked(failed) {
    try {
        if (failed) sessionStorage.setItem(warning, "1");
    } finally { location.reload(); }
}

export function takeWarning() {
    try {
        const failed = sessionStorage.getItem(warning);
        sessionStorage.removeItem(warning);
        return !!failed;
    } catch { return false; }
}

export function removeLegacy() {
    return new Promise((resolve, reject) => {
        const request = indexedDB.deleteDatabase(name);
        request.onblocked = () => reject(Error("Close older tabs to finish deletion"));
        request.onerror = () => reject(request.error);
        request.onsuccess = resolve;
    });
}

export async function download(filename, stream) {
    const blob = new Blob([await stream.arrayBuffer()], { type: "text/plain" });
    const link = document.createElement("a");
    link.href = URL.createObjectURL(blob);
    link.download = filename;
    link.click();
    setTimeout(() => URL.revokeObjectURL(link.href), 30000);
}

let stop;
export function watchIdle(handler) {
    stop?.();
    const events = ["pointerdown", "keydown", "input", "wheel", "focus", "visibilitychange"];
    const timeout = 30 * 60 * 1000;
    let last = Date.now();
    function check(event) {
        if (Date.now() - last >= timeout) {
            stop();
            handler.invokeMethodAsync("IdleLock");
        } else if (event?.isTrusted && event.type !== "visibilitychange" && event.type !== "focus") {
            last = Date.now();
        }
    }
    const timer = setInterval(check, 1000);
    for (const event of events) window.addEventListener(event, check, true);
    stop = () => {
        clearInterval(timer);
        for (const event of events) window.removeEventListener(event, check, true);
    };
}
export function stopIdle() { stop?.(); }

export function watchDrafts(callback) {
    document.addEventListener("visibilitychange", () => {
        if (document.hidden) callback.invokeMethodAsync("PageHidden");
    });
}
