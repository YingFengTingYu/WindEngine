import { transientDownload } from './wind-transfer.mjs';
import { toyBundles } from './wind-runtime-info.mjs';
import { restoreBlocks, transferLength } from './wind-bundle-blocks.mjs';
import { optionalStorage } from './wind-storage.mjs';

// Both loaders use the same binary records to locate payloads and select derived textures.
export function readCatalog(bytes) {
    const utf8 = new TextDecoder('utf-8', {fatal:true});
    const signature = utf8.decode(bytes.subarray(0, 8));
    if (signature !== 'WindCat4' && signature !== 'WindCat5') throw new Error('Unsupported binary asset catalog version.');
    const view = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength);
    const strings = [];
    let offset = 8;
    function take(n) {
        if (n < 0 || n > bytes.length - offset) throw new Error('Truncated Wind catalog');
        const start = offset; offset += n; return start;
    }
    function int() { return view.getInt32(take(4), true); }
    function string() {
        const token = int();
        if (token >= 0) {
            if (token >= strings.length) throw new Error('Invalid catalog string');
            return strings[token];
        }
        const start = take(~token), value = utf8.decode(bytes.subarray(start, offset));
        strings.push(value); return value;
    }
    function array(read, minimum) {
        const count = int();
        if (count < 0 || count > Math.min(1000000, (bytes.length - offset) / minimum)) throw new Error('Invalid catalog count');
        return Array.from({length:count}, read);
    }
    const names = () => array(string, 4);
    const version = int(), pkg = string(), startup = names();
    const bundles = array(() => {
        const name = string(), start = take(32);
        const hash = Array.from(bytes.subarray(start, offset), n => n.toString(16).padStart(2, '0')).join('');
        const length = Number(view.getBigInt64(take(8), true));
        return {name, hash, length, dependencies:names()};
    }, 48);
    const flag = () => { const n = bytes[take(1)]; if (n > 1) throw new Error('Invalid catalog flag'); return n; };
    function details(r, type) {
        r.owner = string();
        r.blob = bytes.subarray(take(32), offset);
        array(() => {
            const name = string(); string();
            if (type === 'wind.image' && name === 'atlas') r.region = true;
        }, 8);
        if (flag()) {
            r.encoding = string(); r.alpha = string(); r.space = string();
            r.mips = array(() => {
                const at = take(24);
                return {w:view.getInt32(at,true), h:view.getInt32(at+4,true), bytes:bytes.subarray(at, at+24)};
            }, 24);
        }
        if (flag()) { take(16); flag(); }
    }
    let resources;
    if (signature === 'WindCat4') {
        resources = array(() => ({id:string(), bundle:string(), dependencies:names()}), 12);
        for (const r of resources) {
            string(); const type = string(); int(); details(r, type);
        }
    } else {
        resources = array(() => {
            const id = string(), group = string(), type = string(), version = int();
            const variants = array(() => {
                const locale = string(), scale = view.getFloat32(take(4), true), quality = string();
                const source = {id, locale, scale, quality, bundle:string(), dependencies:names()};
                details(source, type);
                return source;
            }, 62);
            if (!variants.length) throw new Error('Missing asset source ' + id);
            return {id, group, type, version, variants};
        }, 72);
    }
    if (offset !== bytes.length) throw new Error('Unexpected catalog data');
    return {version, package:pkg, startup, bundles, resources};
}

export function readCatalogNames(bytes) {
    const utf8 = new TextDecoder('utf-8', {fatal:true});
    if (bytes[0] !== 87 || utf8.decode(bytes.subarray(0, 8)) !== 'WindLst2')
        throw new Error('Invalid binary catalog list');
    const names = [];
    for (let offset = 8; offset < bytes.length;) {
        const n = bytes[offset++];
        if (n === 0 || n > 240 || n > bytes.length - offset) throw new Error('Invalid catalog filename length');
        names.push(utf8.decode(bytes.subarray(offset, offset + n)));
        offset += n;
    }
    return names;
}

const hex = bytes => Array.from(bytes, b => b.toString(16).padStart(2,'0')).join('');
async function textureKey(resource, supports) {
    const {encoding, alpha, space, mips, blob} = resource;
    if (!encoding || ['rgba8888','rgba4444','rgb565','rgba5551'].includes(encoding)) return null;
    const basis = encoding === 'etc1s' || encoding === 'uastc';
    // Match TextureUploadPlanner and BasisCapabilities: these are runtime outputs.
    const candidates = encoding === 'etc1s'
        ? ['etc1','etc2-rgba','bc3','bc1','bc7','astc4x4','pvrtc1-4-rgb','pvrtc1-4',
            'pvrtc2-4','atc-rgb','atc-rgba-interpolated','fxt1-rgb']
        : ['astc4x4','bc7','etc2-rgba','bc3','bc1','etc1','pvrtc1-4-rgb','pvrtc1-4'];
    const opaqueOnly = ['etc1','bc1','pvrtc1-4-rgb','atc-rgb','fxt1-rgb'];
    const pot = n => n > 0 && (n & (n - 1)) === 0;
    function select(levels) {
        if (!basis && supports(encoding, levels)) return encoding;
        if (basis) {
            const compressed = candidates.find(f => (!opaqueOnly.includes(f) || alpha === 'opaque') &&
                (!f.startsWith('pvrtc1-') || pot(levels[0].w) && pot(levels[0].h)) && supports(f, levels));
            if (compressed) return compressed;
        }
        if (['rgba8888','bgra8888'].some(f => supports(f, levels))) return 'rgba8888';
        return null;
    }
    let levels = mips.length, target = select(mips);
    if (!target) {
        levels = 1;
        target = select([mips[0]]) ?? 'rgba8888';
    }
    if (target === encoding) return null;
    const count = new Uint8Array(4); new DataView(count.buffer).setInt32(0,levels,true);
    const utf8 = new TextEncoder();
    const fields = [utf8.encode('WindEngine/texture-decoder-v1'),blob,
        utf8.encode([encoding,alpha,space,target].join('\0')),count,...mips.map(m=>m.bytes)];
    const data = new Uint8Array(fields.reduce((n, item) => n + item.length, 0));
    let offset = 0;
    for (const item of fields) {data.set(item,offset); offset+=item.length;}
    const pixelBytes = mips.slice(0,levels).reduce((n,m) => {
        if (target === 'rgba8888') return n + m.w*m.h*4;
        const w = Math.ceil(m.w / 4), h = Math.ceil(m.h / 4);
        if (target.startsWith('pvrtc1-')) return n + Math.max(2, w) * Math.max(2, h) * 8;
        if (target === 'fxt1-rgb') return n + Math.ceil(m.w / 8) * h * 16;
        return n + w * h * (['etc1','bc1','pvrtc2-4','atc-rgb'].includes(target) ? 8 : 16);
    },0);
    return {key:hex(new Uint8Array(await crypto.subtle.digest('SHA-256',data))), length:pixelBytes};
}

// Start the small catalog requests during WASM transfer, after the game has authorized the session.
// The asset store consumes each response once, in list order, and owns validation and snapshot fallback.
export function preloadCatalogs(listUrl, fetchFile) {
    const pending = new Map();
    function start(url) {
        const request = Promise.resolve().then(() => fetchFile(url, {cache:'no-cache'})).catch(() => null);
        pending.set(url.href, request);
        return request;
    }
    const list = start(listUrl);
    pending.set(listUrl.href, list.then(async response => {
        if (!response?.ok) return response;
        const names = readCatalogNames(new Uint8Array(await response.clone().arrayBuffer()));
        for (const name of names) {
            if (!/^[A-Za-z0-9._-]+\.catalog$/.test(name)) break;
            const url = new URL(name, listUrl);
            if (!pending.has(url.href)) start(url);
        }
        return response;
    }).catch(() => list)); // Leave the original response for normal error handling.
    return async (url, options) => {
        const request = pending.get(url.href);
        if (!request) return fetchFile(url, options);
        pending.delete(url.href);
        return await request ?? fetchFile(url, options);
    };
}

// Synchronous WASM reads address immutable buffers pinned by startup or a scene lease.
export async function openBrowserAssets(listUrl, fetchFile = fetch, cacheStorage = optionalStorage(() => globalThis.caches), gameId = new URL(listUrl).pathname, retainTextures, supports = () => false) {
    let cache = await optionalStorage(() => cacheStorage?.open(gameId + '-content-v1'))?.catch(() => null);
    const snapshot = new URL(listUrl);
    snapshot.searchParams.set('wind-catalog-snapshot', '1');
    // Hold a shared lock for this snapshot's whole lifetime, including downloads.
    // Sweeps can only run between sessions, so older tabs can still acquire lazily.
    const locks = optionalStorage(() => globalThis.navigator?.locks);
    let releaseLock;
    if (cache && locks) {
        const name = gameId + '-content-versions';
        await locks.request(name, {ifAvailable:true}, async lock => {
            if (!lock) return;
            const saved = await cache.match(snapshot);
            if (!saved) return;
            const chunks = snapshotReader(new Uint8Array(await saved.arrayBuffer()));
            const hashes = new Set();
            for (const _ of readCatalogNames(chunks())) for (const b of readCatalog(chunks()).bundles) hashes.add(b.hash);
            for (const request of await cache.keys()) {
                const match = /^\/\.wind-assets\/([a-f0-9]{64})\.bundle(?:\.blocks)?(?:\.part)?$/.exec(new URL(request.url).pathname);
                if (match && !hashes.has(match[1])) await cache.delete(request);
            }
        }).catch(() => {});
        const held = new Promise(resolve => {releaseLock = resolve;});
        // A restricted WebView may expose the API but deny lock acquisition.
        await new Promise((resolve,reject) => locks.request(name,{mode:'shared'}, () => {resolve(); return held;}).catch(reject))
            .catch(() => { cache = null; });
    }
    function attach(store) {
        const close = store.dispose;
        store.dispose = () => {try {close();} finally {releaseLock?.();}};
        return store;
    }
    const metadata = [];
    const read = async url => {
        const readBytes = async policy => new Uint8Array(await (await fetchOk(fetchFile, url, {cache:policy})).arrayBuffer());
        let bytes;
        try { bytes = await readBytes('no-cache'); }
        catch (error) {
            if (!transientDownload(error)) throw error;
            bytes = await readBytes('reload');
        }
        if (cache) {
            const length = new Uint8Array(4);
            new DataView(length.buffer).setUint32(0, bytes.length, true);
            metadata.push(length, bytes);
        }
        return bytes;
    };
    try {
        const store = await openVersion(listUrl, fetchFile, cache, read, retainTextures, supports);
        if (cache) await cache.put(snapshot, new Response(new Blob(metadata))).catch(() => {});
        return attach(store);
    } catch (error) {
        const cached = await cache?.match(snapshot).catch(() => null);
        try {
            if (!cached) throw error;
            const next = snapshotReader(new Uint8Array(await cached.arrayBuffer()));
            return attach(await openVersion(listUrl, fetchFile, cache, next, retainTextures, supports));
        } catch (failure) {releaseLock?.(); throw failure;}
    }
}

function snapshotReader(data) {
    const view = new DataView(data.buffer,data.byteOffset,data.byteLength);
    let offset = 0;
    return () => {
        if (offset > data.length-4) throw new Error('Truncated catalog snapshot');
        const length = view.getUint32(offset,true); offset += 4;
        if (length > data.length-offset) throw new Error('Truncated catalog snapshot');
        offset += length; return data.subarray(offset-length,offset);
    };
}

async function fetchOk(fetchFile, url, options) {
    const response = await fetchFile(url, options);
    if (!response.ok) throw new Error('Failed to fetch ' + url + ' (' + response.status + ')');
    return response;
}

async function openVersion(listUrl, fetchFile, cache, readMetadata, retainTextures, supports) {
    const catalogs = new Map(), addresses = new Map(), files = new Map(), pins = [];
    let disposed = false, running = 0;
    const waiting = [];
    async function matchesBundle(bytes, file) {
        return bytes.length === file.length &&
            hex(new Uint8Array(await crypto.subtle.digest('SHA-256', bytes))) === file.hash;
    }
    async function download(file, url, cacheKey, signal, repair) {
        const part = new URL(cacheKey.href + (file.copies ? '.blocks.part' : '.part'));
        const saved = await cache?.match(part).catch(() => null);
        let prefix = saved ? new Uint8Array(await saved.arrayBuffer()) : null;
        if (prefix?.length >= file.transferLength) prefix = null;
        for (let attempt = 0;; attempt++) {
            signal.throwIfAborted();
            const start = prefix?.length ?? 0;
            const options = start ? {signal, headers:{Range:'bytes=' + start + '-'}} : {signal};
            if (repair) options.cache = 'reload';
            const response = await fetchFile(url, options);
            if (start && (response.status === 416 || (response.status === 206 &&
                response.headers.get('Content-Range') !== 'bytes ' + start + '-' + (file.transferLength - 1) + '/' + file.transferLength))) {
                await response.body?.cancel();
                prefix = null;
                continue;
            }
            if (response.status === 200) prefix = null;
            else if (!start || response.status !== 206) {
                await response.body?.cancel();
                if (attempt < 2 && (response.status === 408 || response.status === 429 || response.status >= 500)) {
                    await new Promise(resolve => setTimeout(resolve, 200 * (1 << attempt)));
                    continue;
                }
                throw new Error('Failed to fetch ' + url + ' (' + response.status + ')');
            }
            const reader = response.body.getReader();
            const chunks = prefix ? [prefix] : [];
            let length = prefix?.length ?? 0;
            const state = file.transfer;
            state.ready = length;
            try {
                for (;;) {
                    const {value, done} = await reader.read();
                    if (done) break;
                    if (value.length > file.transferLength - length) {
                        await reader.cancel();
                        throw new Error('Oversized bundle ' + file.hash);
                    }
                    chunks.push(value);
                    length += value.length;
                    state.ready = length;
                    state.network += value.length;
                    signal.throwIfAborted();
                }
                if (length !== file.transferLength) throw new Error('Incomplete bundle ' + file.hash);
            } catch (error) {
                if (length > 0 && length < file.transferLength && cache)
                    await cache.put(part, new Response(new Blob(chunks))).catch(() => {});
                throw error;
            } finally { reader.releaseLock(); }
            const literals = new Uint8Array(file.transferLength);
            let offset = 0;
            for (const chunk of chunks) { literals.set(chunk, offset); offset += chunk.length; }
            if (saved) await cache.delete(part).catch(() => {});
            const bytes = file.copies ? restoreBlocks(literals, file.length, file.copies) : literals;
            if (await matchesBundle(bytes, file)) return bytes;
            if (!prefix) throw new Error('Bundle checksum failed: ' + file.hash);
            prefix = null;
        }
    }
    async function load(file, signal) {
        if (running === 4) await new Promise(resolve => waiting.push(resolve));
        else running++;
        try {
            signal.throwIfAborted();
            const url = new URL(file.hash + (file.copies ? '.blocks.bin' : '.bundle'), listUrl);
            const cacheKey = new URL('/.wind-assets/' + file.hash + '.bundle', listUrl);
            const cached = await cache?.match(cacheKey).catch(() => null);
            if (cached) {
                const data = await cached.arrayBuffer().catch(() => null);
                if (data && await matchesBundle(new Uint8Array(data), file)) return new Uint8Array(data);
                await cache.delete(cacheKey).catch(() => false);
            }
            let bytes;
            try {
                bytes = await download(file, url, cacheKey, signal, !!cached);
            } catch (error) {
                if (signal.aborted || !transientDownload(error)) throw error;
                // download() saved any partial body and can resume it on this second attempt.
                bytes = await download(file, url, cacheKey, signal, true);
            }
            if (cache) await cache.put(cacheKey, new Response(bytes)).catch(() => {});
            return bytes;
        } finally {
            if (waiting.length) waiting.shift()();
            else running--;
        }
    }
    function retain(path, key) { return retainBundles(path, [key]); }
    function retainBundles(path, keys) {
        if (disposed) throw new Error('Asset store closed');
        const visited = new Set(), physical = new Set();
        const pending = Array.from(new Set(keys), key => catalogs.get(path)?.get(key));
        while (pending.length) {
            const bundle = pending.pop();
            if (!bundle) throw new Error('Unresolved bundle dependency for ' + keys + ' in ' + path);
            if (visited.has(bundle)) continue;
            visited.add(bundle);
            physical.add(files.get('wind-assets/' + bundle.hash + '.bundle'));
            for (const dep of bundle.dependencies) pending.push(bundle.siblings.get(dep));
            for (const id of bundle.imports) pending.push(...(addresses.get(id) ?? [undefined]));
        }
        const ready = [], transfers = [];
        let totalBytes = 0;
        for (const file of physical) {
            totalBytes += file.transferLength;
            if (!file.users++) {
                const controller = file.controller = new AbortController();
                const transfer = file.transfer = {ready:0, network:0, complete:false};
                file.ready = (async () => {
                    const payloads = file.resources.filter(r => !r.region);
                    if (file.resources.length && !payloads.length) return;
                    const keys = retainTextures ? await Promise.all(payloads.map(r => textureKey(r,supports))) : [];
                    controller.signal.throwIfAborted();
                    const lease = file.textures = retainTextures?.(file.hash, keys.filter(Boolean));
                    const restored = await lease?.ready;
                    controller.signal.throwIfAborted();
                    if (keys.length && keys.every(k => k && restored?.has(k.key))) return;
                    const bytes = await load(file, controller.signal);
                    controller.signal.throwIfAborted();
                    file.bytes = bytes;
                })().then(() => { transfer.ready = file.transferLength; transfer.complete = true; });
            }
            transfers.push(file.transfer);
            ready.push(file.ready);
        }
        let active = true;
        return { ready: Promise.all(ready), get progress() {
            let readyBytes = 0, networkBytes = 0, readyBundles = 0;
            for (const state of transfers) {
                readyBytes += state.ready;
                networkBytes += state.network;
                if (state.complete) readyBundles++;
            }
            return {totalBytes, readyBytes, networkBytes, readyBundles, totalBundles:transfers.length};
        }, release() {
            if (!active) return;
            active = false;
            for (const file of physical) if (--file.users === 0) {
                file.controller.abort();
                file.textures?.release();
                file.textures = null;
                file.bytes = file.ready = file.controller = null;
            }
        } };
    }
    function dispose() {
        if (disposed) return;
        disposed = true;
        for (const pin of pins) pin.release();
        for (const file of files.values()) {
            file.controller?.abort();
            file.textures?.release();
        }
        files.clear();
        catalogs.clear();
        addresses.clear();
    }
    try {
        const names = readCatalogNames(await readMetadata(listUrl));
        if (!names.length) throw new Error('Empty asset catalog list');
        const startup = [];
        for (const name of names) {
            if (!/^[A-Za-z0-9._-]+\.catalog$/.test(name)) throw new Error('Invalid catalog name');
            const path = 'wind-assets/' + name;
            const bytes = await readMetadata(new URL(name, listUrl));
            const catalog = readCatalog(bytes);
            if (catalog.version !== 1 || catalogs.has(path)) throw new Error('Invalid asset catalog ' + name);
            files.set(path, {bytes, length:bytes.length});
            const bundles = new Map();
            for (const bundle of catalog.bundles) {
                if (!/^[a-f0-9]{64}$/.test(bundle.hash) || !Number.isSafeInteger(bundle.length) || bundle.length < 12 || bundles.has(bundle.name))
                    throw new Error('Invalid bundle directory');
                bundle.siblings = bundles;
                bundle.imports = new Set();
                bundles.set(bundle.name, bundle);
                const address = 'wind-assets/' + bundle.hash + '.bundle';
                if (!files.has(address)) {
                    const copies = toyBundles[bundle.hash];
                    files.set(address, {hash:bundle.hash, length:bundle.length, users:0, resources:[],
                        copies, transferLength:transferLength(bundle.length, copies)});
                } else if (files.get(address).length !== bundle.length) throw new Error('Conflicting bundle lengths');
            }
            catalogs.set(path, bundles);
            for (const record of catalog.resources) {
                const address = catalog.package + ':' + record.id;
                if (addresses.has(address)) throw new Error('Duplicate asset address ' + address);
                const locations = new Set();
                for (const resource of record.variants ?? [record]) {
                    const bundle = bundles.get(resource.bundle), owner = bundles.get(resource.owner);
                    if (!bundle || !owner) throw new Error('Invalid asset bundle for ' + address);
                    files.get('wind-assets/' + owner.hash + '.bundle').resources.push(resource);
                    locations.add(bundle);
                    for (const dependency of resource.dependencies) {
                        const split = dependency.indexOf(':');
                        if (split >= 0 && dependency.slice(0, split) !== catalog.package) bundle.imports.add(dependency);
                    }
                }
                addresses.set(address, locations);
            }
            for (const key of catalog.startup) startup.push([path, key]);
        }
        for (const [path, key] of startup) pins.push(retain(path, key));
        await Promise.all(pins.map(pin => pin.ready));
    } catch (error) { dispose(); throw error; }
    function retainCatalog(path) {
        const catalog = catalogs.get(path);
        if (!catalog) throw new Error('Unknown asset catalog ' + path);
        return retainBundles(path, catalog.keys());
    }
    return {retain, retainBundles, retainCatalog, dispose, length(path) { return files.get(path).length; },
        read(path, offset, target) {
            const file = files.get(path);
            if (!file?.bytes) throw new Error('Asset has not been prepared: ' + path);
            if (!Number.isSafeInteger(offset) || offset < 0 || offset > file.length - target.length) throw new RangeError('Asset read out of bounds');
            target.set(file.bytes.subarray(offset, offset + target.length));
        }
    };
}
