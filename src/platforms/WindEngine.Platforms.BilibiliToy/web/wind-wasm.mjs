import { fetchWithIdleTimeout, transientDownload } from './wind-transfer.mjs';

// Bootsharp accepts a preloaded ArrayBuffer. Keep it compressed over the wire and in CacheStorage.
async function readBytes(response, length, progress) {
    if (!response.ok) throw new Error('Toy runtime download failed (' + response.status + ')');
    if (!response.body?.getReader) {
        const bytes = new Uint8Array(await response.arrayBuffer());
        if (bytes.length !== length) throw new Error('Invalid Toy runtime size');
        progress?.(length, length);
        return bytes;
    }
    const bytes = new Uint8Array(length);
    const reader = response.body.getReader();
    let received = 0;
    try {
        for (;;) {
            const { done, value } = await reader.read();
            if (done) break;
            if (received + value.length > length) {
                await reader.cancel();
                throw new Error('Invalid Toy runtime size');
            }
            bytes.set(value, received);
            received += value.length;
            progress?.(received, length);
        }
    } finally {
        reader.releaseLock();
    }
    if (received !== length) throw new Error('Incomplete Toy runtime');
    return bytes;
}

async function verify(bytes, expected) {
    const digest = new Uint8Array(await crypto.subtle.digest('SHA-256', bytes));
    return Array.from(digest, n => n.toString(16).padStart(2, '0')).join('') === expected;
}

async function decompress(bytes, size) {
    if (typeof DecompressionStream === 'function') {
        const stream = new Blob([bytes]).stream().pipeThrough(new DecompressionStream('gzip'));
        return (await readBytes(new Response(stream), size)).buffer;
    }
    // The packer's verified GZipStream data has a fixed header and trailer. Keep the JS decoder
    // out of the normal module graph on current WebViews.
    if (bytes[0] !== 31 || bytes[1] !== 139 || bytes[2] !== 8 || bytes[3] !== 0)
        throw new Error('Unexpected Toy compression format');
    const { default: inflate } = await import('./vendor/tiny-inflate.mjs');
    const plain = inflate(bytes.subarray(10, -8), new Uint8Array(size));
    if (plain.length !== size) throw new Error('Invalid Toy WASM size');
    return plain.buffer;
}

async function openCache(url) {
    try {
        return await globalThis.caches?.open('wind-toy-wasm-v1:' + new URL('.', url).pathname);
    } catch {
        return null;
    }
}

async function remember(cache, url, bytes) {
    await cache.put(url, new Response(bytes));
    // Keep one version in this site's private runtime cache. Never clear game files or saves.
    for (const key of await cache.keys())
        if (key.url !== url.href) await cache.delete(key);
}

export async function loadToyWasm(info, progress) {
    if (!info) return null;
    const url = new URL(info.path, import.meta.url);
    const cache = await openCache(url);
    const saved = await cache?.match(url).catch(() => null);
    if (saved) {
        const bytes = await readBytes(saved, info.bytes).catch(() => null);
        if (bytes && await verify(bytes, info.hash)) {
            progress?.(info.bytes, info.bytes);
            return decompress(bytes, info.size);
        }
        await cache.delete(url).catch(() => {});
    }
    // The URL is content-addressed. Only force a new download to repair a bad cache entry.
    for (let attempt = 0; attempt < 2; attempt++) {
        let bytes;
        try {
            const response = await fetchWithIdleTimeout(url, { cache: saved || attempt ? 'reload' : 'force-cache' });
            if (!attempt && (response.status >= 500 || response.status === 408)) {
                await response.body?.cancel();
                continue;
            }
            bytes = await readBytes(response, info.bytes, progress);
        } catch (error) {
            if (!attempt && transientDownload(error)) continue;
            throw error;
        }
        if (!await verify(bytes, info.hash)) continue;
        if (cache) void remember(cache, url, bytes).catch(() => {});
        return decompress(bytes, info.size);
    }
    throw new Error('Toy runtime checksum mismatch');
}
