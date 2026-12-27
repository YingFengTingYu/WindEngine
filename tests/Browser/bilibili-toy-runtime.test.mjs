import test from 'node:test';
import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { gzipSync } from 'node:zlib';
import { preloadCatalogs } from '../../src/platforms/WindEngine.Platforms.BilibiliToy/web/wind-assets.mjs';
import { restoreBlocks, transferLength } from '../../src/platforms/WindEngine.Platforms.BilibiliToy/web/wind-bundle-blocks.mjs';
import { fetchWithIdleTimeout, transientDownload } from '../../src/platforms/WindEngine.Platforms.BilibiliToy/web/wind-transfer.mjs';
import { loadToyWasm } from '../../src/platforms/WindEngine.Platforms.BilibiliToy/web/wind-wasm.mjs';

const original = Buffer.from('WASM test data.'.repeat(3000));
const payload = gzipSync(original);
const descriptor = {
    path: '../runtime/wasm/probe.wasm.bin',
    hash: createHash('sha256').update(payload).digest('hex'),
    size: original.length,
    bytes: payload.length,
};

function replaceGlobal(t, key, value) {
    const original = Object.getOwnPropertyDescriptor(globalThis, key);
    Object.defineProperty(globalThis, key, {value, configurable: true});
    t.after(() => {
        if (original) Object.defineProperty(globalThis, key, original);
        else delete globalThis[key];
    });
}

test('an unpackaged site delegates to Bootsharp and never downloads the ZIP runtime', async t => {
    replaceGlobal(t, 'fetch', () => assert.fail('unexpected fetch'));
    assert.equal(await loadToyWasm(null), null);
});

test('cold start reports compressed transfer progress, warm start reads only verified cache bytes', async t => {
    let cached, requests = 0;
    const progress = [];
    replaceGlobal(t, 'caches', {open: async () => ({
        match: async () => cached?.clone(),
        put: async (_, response) => { cached = response; },
        keys: async () => [],
        delete: async () => { cached = undefined; },
    })});
    replaceGlobal(t, 'fetch', async (_, options) => {
        assert.equal(options.cache, requests === 0 ? 'force-cache' : 'reload');
        requests++;
        return new Response(new ReadableStream({
            start(controller) {
                controller.enqueue(payload.subarray(0, 12));
                controller.enqueue(payload.subarray(12));
                controller.close();
            }
        }));
    });
    assert.deepEqual(Buffer.from(await loadToyWasm(descriptor, (...args) => progress.push(args))), original);
    assert.deepEqual(progress, [[12,payload.length], [payload.length,payload.length]]);
    assert.deepEqual(Buffer.from(await loadToyWasm(descriptor)), original);
    assert.equal(requests, 1);
    cached = new Response(new Uint8Array(payload.length));
    assert.deepEqual(Buffer.from(await loadToyWasm(descriptor)), original);
    assert.equal(requests, 2);
});

test('a restricted browser can boot with no cache or native decompression', async t => {
    replaceGlobal(t, 'DecompressionStream', undefined);
    replaceGlobal(t, 'caches', {open() {throw new DOMException('denied', 'SecurityError');}});
    replaceGlobal(t, 'fetch', async () => new Response(payload));
    assert.deepEqual(Buffer.from(await loadToyWasm(descriptor)), original);
});

test('reject a truncated or replaced runtime before invoking the decoder', async t => {
    let calls = 0;
    replaceGlobal(t, 'fetch', async () => new Response(calls++ === 0 ? payload.subarray(1) : new Uint8Array(payload.length)));
    await assert.rejects(loadToyWasm(descriptor), /Incomplete/);
    await assert.rejects(loadToyWasm(descriptor), /checksum mismatch/);
    assert.equal(calls, 3);
});

test('compact transfers reconstruct exact bytes including adjacent and chained copies', () => {
    const copies = [3, 0, 3, 6, 1, 4, 11, 6, 4];
    const literals = new Uint8Array([1, 2, 3, 4, 5]);
    assert.equal(transferLength(16, copies), 5);
    assert.equal(transferLength(16), 16);
    assert.deepEqual([...restoreBlocks(literals, 16, copies)],
        [1,2,3, 1,2,3, 2,3,1,2, 4, 2,3,1,2, 5]);
});

test('malformed compact ranges cannot overlap or read uninitialized output', () => {
    for (const copies of [[4], [0,0,1], [4,-1,2], [4,0,0], [4,0,3,5,0,1], [7,0,2], [4,0.5,2]])
        assert.throws(() => transferLength(8, copies), /copy/);
    assert.throws(() => restoreBlocks(Uint8Array.of(1), 6, [3,0,3]), /Incomplete/);
});

test('prefetch queues catalogs once, protects path boundaries and passes through bundle options', async () => {
    const list = new URL('https://example.invalid/toy/wind/wind-assets/catalogs.list');
    const asked = [];
    const prepared = preloadCatalogs(list, async (url, options) => {
        asked.push([url.pathname.split('/').at(-1), options]);
        return new Response(url.href === list.href ?
            'WindLst2\x0ca123.catalog\x0cb123.catalog\x0c../a.catalog' : url.href);
    });
    const response = await prepared(list);
    assert.ok((await response.text()).startsWith('WindLst2'));
    assert.deepEqual(asked.map(x => x[0]), ['catalogs.list', 'a123.catalog', 'b123.catalog']);
    for (const name of ['a123.catalog', 'b123.catalog']) {
        const url = new URL(name, list);
        assert.equal(await (await prepared(url)).text(), url.href);
    }
    const options = {headers: {Range:'bytes=4096-'}};
    await prepared(new URL('demo.bundle', list), options);
    assert.equal(asked.length, 4);
    assert.equal(asked[3][1], options);
});

test('failed speculation falls through to the normal asset fetch', async () => {
    let tries = 0;
    const list = new URL('https://example.invalid/toy/catalogs.list');
    const prepared = preloadCatalogs(list, async () => {
        if (!tries++) throw new Error('offline');
        return new Response('retry');
    });
    assert.equal(await (await prepared(list)).text(), 'retry');
    assert.equal(tries, 2);
});

test('a hung connection and a stalled body time out, but releasing a lease never retries', async t => {
    replaceGlobal(t, 'fetch', async (url, {signal}) => {
        const stop = reject => signal.addEventListener('abort', () => reject(signal.reason), {once:true});
        if (url === 'headers') return new Promise((_, reject) => stop(reject));
        return new Response(new ReadableStream({
            start(stream) {
                stream.enqueue(Uint8Array.of(7));
                stop(reason => stream.error(reason));
            }
        }));
    });
    await assert.rejects(fetchWithIdleTimeout('headers', {}, 15), e => e.name === 'TimeoutError' && transientDownload(e));
    const body = await fetchWithIdleTimeout('body', {}, 15);
    await assert.rejects(body.arrayBuffer(), {name: 'TimeoutError'});
    const controller = new AbortController();
    const pending = fetchWithIdleTimeout('headers', {signal:controller.signal}, 3000);
    controller.abort();
    await assert.rejects(pending, e => e.name === 'AbortError' && !transientDownload(e));
});

test('a continuous download can exceed the idle timeout and preserve Range headers', async t => {
    replaceGlobal(t, 'fetch', async (_, {signal}) => {
        const body = new ReadableStream({
            async pull(stream) {
                await new Promise(resolve => setTimeout(resolve, 12));
                signal.throwIfAborted();
                stream.enqueue(Uint8Array.of(++sent));
                if (sent === 9) stream.close();
            }
        });
        return new Response(body, {status:206, headers:{'Content-Range':'bytes 10-18/19'}});
    });
    let sent = 0;
    const response = await fetchWithIdleTimeout('resume', {}, 85);
    assert.equal(response.status, 206);
    assert.equal(response.headers.get('Content-Range'), 'bytes 10-18/19');
    assert.deepEqual([...new Uint8Array(await response.arrayBuffer())], [1,2,3,4,5,6,7,8,9]);
});

test('a broken runtime request retries once without reusing the failed HTTP response', async t => {
    const modes = [];
    replaceGlobal(t, 'fetch', async (_, options) => {
        modes.push(options.cache);
        if (modes.length === 1) throw new TypeError('network unavailable');
        return new Response(payload);
    });
    assert.deepEqual(Buffer.from(await loadToyWasm(descriptor)), original);
    assert.deepEqual(modes, ['force-cache', 'reload']);
});
