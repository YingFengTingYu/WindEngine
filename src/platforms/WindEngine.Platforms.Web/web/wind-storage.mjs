// User files are small. Keep a synchronous journal until each IndexedDB transaction commits,
// including when the page closes immediately after the user saves a loadout.
export async function openGameStorage(gameId, fs, databaseFactory = globalThis.indexedDB, journal = globalThis.localStorage) {
    if (!/^[a-z0-9][a-z0-9._-]*$/i.test(gameId)) throw new Error('Invalid storage game ID');
    const prefix = gameId + ':userdata:';
    const previous = gameId + ':';
    const mirror = new Map();
    let db;
    if (databaseFactory) {
        const opened = databaseFactory.open(gameId + '-storage-v1', 2);
        opened.onupgradeneeded = event => {
            if (event.oldVersion === 0) {
                opened.result.createObjectStore('userdata');
                opened.result.createObjectStore('cache');
            }
            const cache = opened.transaction.objectStore('cache');
            // Older derived files had no physical bundle identity. Other cache folders and saves survive.
            if (event.oldVersion === 1) cache.delete(IDBKeyRange.bound('textures/v1/', 'textures/v1/\uffff'));
            cache.createIndex('textureSizeByTime', ['textureTime', 'size']);
        };
        db = await request(opened);
        db.onversionchange = () => db.close();
        await scan(db, 'userdata', (key, value) => mirror.set(key, value));
    }
    const latest = new Map();
    function persistSetting(key, value) {
        journal.setItem(prefix + key, value);
        mirror.set(key, value);
        if (!db) return;
        const tx = db.transaction('userdata', 'readwrite');
        latest.set(key, tx);
        tx.objectStore('userdata').put(value, key);
        // Keep the journal on errors. A subsequent launch retries it.
        tx.oncomplete = () => {
            if (latest.get(key) !== tx) return;
            latest.delete(key);
            if (journal.getItem(prefix + key) === value) journal.removeItem(prefix + key);
        };
    }
    const pending = [];
    for (let i = 0; i < journal.length; i++) {
        const key = journal.key(i);
        if (key?.startsWith(prefix)) pending.push(key.slice(prefix.length));
    }
    for (const key of pending) persistSetting(key, journal.getItem(prefix + key));
    const onStorage = event => {
        if (event.storageArea === journal && event.key?.startsWith(prefix) && event.newValue !== null)
            mirror.set(event.key.slice(prefix.length), event.newValue);
    };
    globalThis.addEventListener?.('storage', onStorage);
    const root = '/wind-cache/' + gameId;
    if (fs) fs.mkdirTree(root);
    const mounted = fs && db ? mountCache(db, fs, root) : null;
    const restored = new Map();
    return {
        retainTextures(hash, keys = []) {
            if (!fs) return null;
            const path = root + '/textures/v1/';
            let live = true;
            fs.mkdirTree(path);
            const restored = new Set();
            async function restoreKey({key, length}) {
                const name = hash + '-' + key + '.tex';
                const record = await request(db.transaction('cache').objectStore('cache').get('textures/v1/' + name));
                if (!record || !live || record.bytes.length !== length + 32) return;
                const bytes = new Uint8Array(record.bytes.buffer, record.bytes.byteOffset, record.bytes.byteLength);
                const digest = new Uint8Array(await crypto.subtle.digest('SHA-256',bytes.subarray(0,length)));
                if (!live || !digest.every((b,i) => b === bytes[length+i])) return;
                fs.writeFile(path + name, bytes, {canOwn:true});
                restored.add(key);
            }
            const ready = Promise.all(db ? [...new Map(keys.map(k => [k.key,k])).values()].map(restoreKey) : [])
                .then(() => restored).catch(error => { console.warn('Texture cache unavailable', error); return restored; });
            return { ready, release() {
                live = false;
                for (const name of fs.readdir(path)) if (name.startsWith(hash + '-')) {
                    if (mounted) mounted.forget(path + name);
                    else fs.unlink(path + name);
                }
            } };
        },
        restore(folder) {
            if (!fs || !db) return Promise.resolve();
            if (folder.split('/').some(part => !/^[a-z0-9_-][a-z0-9._-]*$/i.test(part))) throw new Error('Invalid cache folder');
            fs.mkdirTree(root + '/' + folder);
            if (!restored.has(folder)) {
                const prefix = folder + '/';
                const pending = scan(db, 'cache', (key, record) => {
                    const file = key.slice(prefix.length);
                    if (file.includes('/') || !file || file === '.' || file === '..') return;
                    const path = root + '/' + key;
                    if (fs.analyzePath(path).exists) return;
                    fs.writeFile(path, record.bytes, {canOwn: true});
                    fs.utime(path, record.time, record.time);
                }, IDBKeyRange.bound(prefix, prefix + '\uffff')).catch(error => { restored.delete(folder); throw error; });
                restored.set(folder, pending);
            }
            return restored.get(folder);
        },
        cacheDirectory: fs ? root : '',
        read: key => journal.getItem(prefix + key) ?? mirror.get(key) ?? journal.getItem(previous + key),
        write: persistSetting,
        close() {
            globalThis.removeEventListener?.('storage', onStorage);
            mounted?.close();
            db?.close();
        },
    };
}

function request(req) {
    return new Promise((resolve, reject) => {
        req.onsuccess = () => resolve(req.result);
        req.onerror = () => reject(req.error);
    });
}

function scan(db, store, visit, range) {
    return new Promise((resolve, reject) => {
        const tx = db.transaction(store);
        const req = tx.objectStore(store).openCursor(range);
        req.onsuccess = () => {
            const cursor = req.result;
            if (cursor) { visit(cursor.key, cursor.value); cursor.continue(); }
        };
        tx.oncomplete = resolve;
        tx.onabort = () => reject(tx.error);
    });
}

// Observe completed atomic file publications. Runtime syscalls and application code use the same FS object.
const mountedFilesystems = new WeakMap();
function mountCache(db, fs, root) {
    let mounts = mountedFilesystems.get(fs);
    if (!mounts) {
        const trimBytes = new WeakMap();
        const rename = fs.rename, unlink = fs.unlink;
        mounts = { roots: new Map(), rename, unlink };
        mountedFilesystems.set(fs, mounts);
        function changed(path, removed) {
            for (const [prefix, database] of mounts.roots) {
                if (!path.startsWith(prefix)) continue;
                try {
                    const key = path.slice(prefix.length);
                    if (removed) {
                        database.transaction('cache','readwrite').objectStore('cache').delete(key);
                    } else {
                        const stat = fs.stat(path);
                        if (!fs.isFile(stat.mode)) return;
                        const record = { bytes: fs.readFile(path), time: stat.mtime.getTime() };
                        const tx = database.transaction('cache','readwrite');
                        const store = tx.objectStore('cache');
                        if (key.startsWith('textures/v1/')) {
                            record.textureTime = record.time;
                            record.size = record.bytes.byteLength;
                            store.put(record, key);
                            // Key cursors carry sizes without reading pixel data for other bundles.
                            const written = (trimBytes.get(database) ?? 8*1024*1024) + record.size;
                            trimBytes.set(database, written);
                            if (written < 8*1024*1024) return;
                            trimBytes.set(database, 0);
                            const cursor = store.index('textureSizeByTime').openKeyCursor(null, 'prev');
                            let total = 0;
                            cursor.onsuccess = () => {
                                const item = cursor.result;
                                if (!item) return;
                                total += item.key[1];
                                if (total > 248 * 1024 * 1024) store.delete(item.primaryKey);
                                item.continue();
                            };
                        } else store.put(record, key);
                        tx.onabort = () => console.warn('Could not persist game cache file', key, tx.error);
                    }
                } catch (error) { console.warn('Game cache unavailable', error); }
                return;
            }
        }
        fs.rename = function(from, to) {
            const result = rename.call(fs, from, to);
            if (from !== to) { changed(from, true); changed(to, false); }
            return result;
        };
        fs.unlink = function(path) {
            const result = unlink.call(fs, path);
            changed(path, true);
            return result;
        };
    }
    const prefix = root + '/';
    if (mounts.roots.has(prefix)) throw new Error('Game cache is already mounted');
    mounts.roots.set(prefix, db);
    return {
        forget: path => mounts.unlink.call(fs, path),
        close() {
            if (!mounts.roots.delete(prefix) || mounts.roots.size) return;
            fs.rename = mounts.rename;
            fs.unlink = mounts.unlink;
            mountedFilesystems.delete(fs);
        },
    };
}
