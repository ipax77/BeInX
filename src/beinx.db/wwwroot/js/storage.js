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

export async function snapshot() {
    const db = await openLegacy();
    if (!db) return null;
    try {
        if (db.version !== 1) throw Error("Unsupported IndexedDB version");
        const names = Array.from(db.objectStoreNames);
        const stores = Object.fromEntries(names.map(table => [table, []]));
        await new Promise((resolve, reject) => {
            const tx = db.transaction(names, "readonly");
            tx.onabort = () => reject(tx.error);
            tx.oncomplete = resolve;
            for (const table of names) {
                const cursor = tx.objectStore(table).openCursor();
                cursor.onsuccess = () => {
                    const row = cursor.result;
                    if (!row) return;
                    stores[table].push({ key: row.key, value: row.value });
                    row.continue();
                };
            }
        });
        return new Blob([JSON.stringify(stores)]);
    } finally { db.close(); }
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
