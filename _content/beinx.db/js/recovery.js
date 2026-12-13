// SqliteWasmBlazor.Crypto 0.9.5-pre owns /databases/.opaque. Only touch its
// slots before initializing the worker, while holding the origin-wide lock.
const directory = "beinx-restore-v1";
const chunk = 1024 * 1024;
const root = () => navigator.storage.getDirectory();
const recovery = async () => (await root()).getDirectoryHandle(directory);
let ownsLock = false;

export async function acquireStorage() {
    if (ownsLock) return true;
    if (!navigator.locks) return !(await findRecovery());
    return new Promise((resolve, reject) => {
        navigator.locks.request("beinx-sqlite", { ifAvailable: true }, lock => {
            ownsLock = !!lock;
            resolve(ownsLock);
            // The browser releases this lock when the page is destroyed.
            if (lock) return new Promise(() => {});
        }).catch(reject);
    });
}

async function findRecovery() {
    // Keep unavailable OPFS distinct from a damaged restore journal.
    const storage = await root().catch(() => { throw Error("StorageUnavailable"); });
    try { return await storage.getDirectoryHandle(directory); }
    catch (e) { if (e.name !== "NotFoundError") throw e; }
}

async function write(dir, name, data) {
    const file = await dir.getFileHandle(name, { create: true });
    const output = await file.createWritable();
    try {
        if (data instanceof Blob) await data.stream().pipeTo(output);
        else {
            await output.write(data);
            await output.close();
        }
    } catch (e) {
        await output.abort().catch(() => {});
        throw e;
    }
}

async function read(dir, name) {
    return (await dir.getFileHandle(name)).getFile();
}

async function slots() {
    const pool = await (await root()).getDirectoryHandle("databases");
    for await (const entry of pool.values())
        if (entry.name !== ".opaque" || entry.kind !== "directory") throw Error("Unexpected pool layout");
    return pool.getDirectoryHandle(".opaque");
}

async function files(dir) {
    const list = [];
    for await (const entry of dir.values()) {
        if (entry.kind !== "file" || !/^[a-z0-9]+$/.test(entry.name)) throw Error("Unexpected slot");
        list.push(entry.name);
    }
    return list.sort();
}

async function fingerprint(file) {
    const hashes = [];
    for (let i = 0; i < file.size; i += chunk) {
        const bytes = await file.slice(i, i + chunk).arrayBuffer();
        hashes.push(btoa(String.fromCharCode(...new Uint8Array(await crypto.subtle.digest("SHA-256", bytes)))));
    }
    return hashes.join("");
}

async function verify(dir, manifest) {
    if (!manifest?.length || JSON.stringify(await files(dir)) !== JSON.stringify(manifest.map(f => f.name)))
        throw Error("Incomplete recovery copy");
    for (const { name, hash } of manifest) {
        if (await fingerprint(await read(dir, name)) !== hash) throw Error("Recovery verification failed");
    }
}

async function snapshot(dir, size) {
    const source = await slots();
    const names = await files(source);
    const copy = await dir.getDirectoryHandle("original", { create: true });
    const manifest = [];
    let databases = 0, bytes = 0;
    for (const name of names) {
        const file = await read(source, name);
        const path = (await file.slice(0, 512).text()).split("\0")[0];
        if (file.size < 4096 || (path && !/^\/databases\/BeInX\.db(?:-wal|-journal|-shm)?$/.test(path)))
            throw Error("Unknown database in pool");
        if (path === "/databases/BeInX.db") databases++;
        bytes += file.size;
    }
    if (databases !== 1) throw Error("Unexpected database count");
    const estimate = await navigator.storage.estimate?.().catch(() => null);
    if (estimate && estimate.quota - estimate.usage < bytes + size + chunk)
        throw new DOMException("Insufficient storage", "QuotaExceededError");

    for (const name of names) {
        const file = await read(source, name);
        await write(copy, name, file);
        manifest.push({ name, hash: await fingerprint(file) });
    }
    await write(dir, "manifest", JSON.stringify(manifest));
    const persisted = await (await read(dir, "manifest")).text();
    if (persisted !== JSON.stringify(manifest)) throw Error("Incomplete recovery manifest");
    await verify(copy, manifest);
}

// A phase update becomes visible on close. A failed first write leaves
// an empty file, before any worker has been allowed to replace a slot.
export async function setPhase(phase) {
    if (!ownsLock) throw Error("Missing storage lock");
    await write(await recovery(), "phase", phase);
}

async function cleanup(dir) {
    // Remove the phase last. A crash during cleanup must never turn a
    // committed restore into a request to roll it back.
    for (const name of ["original", "incoming", "manifest"]) {
        try { await dir.removeEntry(name, { recursive: true }); }
        catch (e) { if (e.name !== "NotFoundError") throw e; }
    }
    try { await dir.removeEntry("phase"); }
    catch (e) { if (e.name !== "NotFoundError") throw e; }
    await (await root()).removeEntry(directory);
}

export async function stageRestore(size) {
    if (!ownsLock || await findRecovery()) throw Error("Cannot secure restore");
    const file = document.getElementById("restoreBackup")?.files[0];
    if (!file || file.size !== size) throw Error("Missing backup");
    const dir = await (await root()).getDirectoryHandle(directory, { create: true });
    try {
        await write(dir, "incoming", file);
        if ((await read(dir, "incoming")).size !== size) throw Error("Incomplete backup");
        await setPhase("staged");
    } catch (e) {
        await cleanup(dir);
        throw e;
    }
}

export async function incomingFile() {
    return read(await recovery(), "incoming");
}

export async function cancelRestore() {
    const dir = await recovery();
    if (await (await read(dir, "phase")).text() !== "ready")
        throw Error("Import already started");
    await cleanup(dir);
}

async function rollback(dir) {
    const copy = await dir.getDirectoryHandle("original");
    const manifest = JSON.parse(await (await read(dir, "manifest")).text());
    await verify(copy, manifest);
    const target = await slots();
    // Discard the failed replacement only after verifying every original
    // slot. The original remains intact even if this copy is interrupted.
    for (const name of await files(target)) await target.removeEntry(name);
    for (const { name } of manifest) await write(target, name, await read(copy, name));
    await verify(target, manifest);
    await setPhase("recovered");
}

export async function prepareRestore() {
    const dir = await findRecovery();
    if (!dir) return "none";
    if (!ownsLock) throw Error("Missing storage lock");
    let phase = "";
    try { phase = await (await read(dir, "phase")).text(); }
    catch (e) { if (e.name !== "NotFoundError") throw e; }

    if (!phase) {
        // An interrupted initial upload can only leave the incoming file.
        // Never discard a possible rollback copy with a missing journal.
        for await (const name of dir.keys())
            if (name !== "incoming" && name !== "phase") throw Error("Missing recovery phase");
    }
    if (phase === "staged") {
        try {
            await snapshot(dir, (await incomingFile()).size);
            await setPhase("ready");
            return "ready";
        } catch (e) {
            await cleanup(dir);
            throw e;
        }
    }
    if (phase === "replacing" || phase === "validating") {
        await rollback(dir);
        phase = "recovered";
    }
    if (!["", "ready", "committed", "recovered"].includes(phase)) throw Error("Unknown recovery phase");
    await cleanup(dir);
    return phase === "ready" ? "cancelled" : phase || "none";
}
