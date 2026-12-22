import test from 'node:test';
import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import {readFile} from 'node:fs/promises';
import { openBrowserAssets, readCatalog, readCatalogNames } from '../../src/platforms/WindEngine.Platforms.Web/web/wind-assets.mjs';
import {bindGalleryVideoBundle} from '../../samples/UiGallery/platforms/UiGallery.Web/video-bundle.mjs';

function catalogBytes(c) {
    const parts = [Buffer.from(c.typed ? 'WindCat5' : 'WindCat4')];
    const int = n => { const b = Buffer.alloc(4); b.writeInt32LE(n); parts.push(b); };
    const str = s => { const b = Buffer.from(s); int(~b.length); parts.push(b); };
    const names = a => {int(a.length); a.forEach(str);};
    int(c.version); str(c.package); names(c.startup); int(c.bundles.length);
    for (const b of c.bundles) {
        str(b.name); parts.push(Buffer.from(b.hash, 'hex'));
        const length = Buffer.alloc(8); length.writeBigInt64LE(BigInt(b.length)); parts.push(length); names(b.dependencies);
    }
    int(c.resources.length);
    if (!c.typed) for (const r of c.resources) {str(r.id); str(r.bundle); names(r.dependencies);}
    for (const r of c.resources) {
        if (c.typed) str(r.id);
        str('group'); str(r.texture || r.atlas ? 'wind.image' : 'wind.binary'); int(1);
        if (c.typed) {
            int(1); str('ja'); int(0x40000000); str('high'); str(r.bundle); names(r.dependencies);
        }
        str(r.bundle);
        parts.push(r.blob ?? Buffer.alloc(32)); int(r.atlas ? 1 : 0);
        if (r.atlas) {str('atlas'); str(r.atlas);}
        if (r.texture) {
            parts.push(Buffer.from([1])); str(r.texture); str(r.alpha ?? 'premultiplied'); str('linear');
            int(1); parts.push(r.mip);
        } else parts.push(Buffer.from([0]));
        parts.push(Buffer.from([0]));
    }
    return Buffer.concat(parts);
}
function listBytesOf(name) {return Buffer.concat([Buffer.from('WindLst2'), Buffer.from([name.length]), Buffer.from(name)]);}

test('reads the binary catalog emitted by windpack and finds the matching physical file', async () => {
    const dir = new URL('../../assets/compiled/', import.meta.url);
    const data = await readFile(new URL('engine.catalog', dir));
    assert.match(data.subarray(0, 8).toString(), /^WindCat[45]$/);
    const catalog = readCatalog(data);
    assert.equal(catalog.package, 'engine');
    assert.ok(catalog.resources.length);
    for (const b of catalog.bundles) {
        const blob = await readFile(new URL(b.hash + '.bundle', dir));
        assert.equal(blob.length, b.length);
        assert.equal(blob.subarray(0, 8).toString(), 'WBundle3');
    }
    assert.throws(() => readCatalog(data.subarray(0, 20)));
});

test('catalog preload, shared dependencies, independent stream slices and verified retries', async () => {
    const catalogName = 'game.catalog', path = 'wind-assets/' + catalogName;
    const list = new URL('https://test.invalid/wind-assets/catalogs.list');
    const data = new Map(), requests = new Map();
    function bundle(name, deps = []) {
        const bytes = Buffer.from(name.repeat(12));
        const hash = createHash('sha256').update(bytes).digest('hex');
        data.set(hash + '.bundle', bytes);
        return {name, hash, length:bytes.length, dependencies:deps};
    }
    const startup = bundle('startup'), art = bundle('art',['shared']), shared = bundle('shared');
    const font = bundle('font');
    data.set(catalogName, catalogBytes({version:1, package:'game', startup:['startup'], bundles:[startup,art,shared],
        resources:[{id:'Title', bundle:'startup', dependencies:['ui:Font']}]}));
    data.set('ui.catalog', catalogBytes({version:1, package:'ui', startup:[], bundles:[font],
        resources:[{id:'Font', bundle:'font', dependencies:[]}]}));
    const listBytes = Buffer.concat([Buffer.from('WindLst2'), Buffer.from([12]), Buffer.from(catalogName), Buffer.from([10]), Buffer.from('ui.catalog')]);
    assert.throws(() => readCatalogNames(listBytes.subarray(0, listBytes.length - 1)));
    data.set('catalogs.list', listBytes);
    const textures = new Set();
    const store = await openBrowserAssets(list, async url => {
        const name = url.pathname.split('/').pop();
        requests.set(name, 1 + (requests.get(name) ?? 0));
        return new Response(data.get(name));
    }, null, 'game', hash => {
        assert.equal(textures.has(hash), false);
        textures.add(hash);
        return {ready: Promise.resolve(), release: () => textures.delete(hash)};
    });
    assert.deepEqual(textures, new Set([startup.hash, font.hash]));
    const address = art.hash + '.bundle', file = 'wind-assets/' + address;
    assert.equal(requests.has(address), false);
    assert.equal(requests.get(font.hash + '.bundle'), 1);
    const actual = data.get(address);
    data.set(address, Buffer.alloc(actual.length));
    const failed = store.retain(path, 'art');
    await assert.rejects(failed.ready, /checksum/);
    failed.release();
    data.set(address, actual);
    const a = store.retain(path, 'art'), b = store.retain(path, 'art');
    await Promise.all([a.ready,b.ready]);
    a.release();
    assert.ok(textures.has(art.hash));
    const slice = new Uint8Array(5);
    store.read(file, 2, slice);
    assert.deepEqual(slice, new Uint8Array(actual.subarray(2,7)));
    assert.equal(requests.get(address), 2);
    assert.throws(() => store.read(file, -1, slice), RangeError);
    b.release();
    assert.ok(!textures.has(art.hash));
    assert.throws(() => store.read(file, 0, slice), /prepared/);
    store.dispose();
    assert.equal(textures.size, 0);
});

test('a group deduplicates physical files and resumes an interrupted stream after release', async () => {
    const bytes = Buffer.from('this bundle spans several chunks');
    const hash = createHash('sha256').update(bytes).digest('hex');
    const name = 'level.catalog', path = 'wind-assets/' + name;
    const list = new URL('https://test.invalid/catalogs.list');
    const catalog = catalogBytes({version:1, package:'level', startup:[], resources:[],
        bundles:['a','b'].map(key => ({name:key, hash, length:bytes.length, dependencies:[]}))});
    const entries = new Map(), starts = [];
    const cache = {open:async () => ({
        match:async key => entries.get(key.href)?.clone(),
        put:async (key, response) => entries.set(key.href, response),
        delete:async key => entries.delete(key.href)
    })};
    const store = await openBrowserAssets(list, async (url, options) => {
        if (url.href === list.href) return new Response(listBytesOf(name));
        if (url.pathname.endsWith('.catalog')) return new Response(catalog);
        starts.push(options.headers?.Range);
        if (starts.length === 1) return new Response(bytes.subarray(0, 9));
        return new Response(bytes.subarray(9), {status:206,
            headers:{'Content-Range':'bytes 9-' + (bytes.length - 1) + '/' + bytes.length}});
    }, cache);
    const first = store.retainBundles(path, ['a','b','a']);
    await assert.rejects(first.ready, /Incomplete/);
    first.release();
    const second = store.retainBundles(path, ['a','b']);
    await second.ready;
    assert.deepEqual(starts, [undefined,'bytes=9-']);
    assert.deepEqual(second.progress, {totalBundles:1, readyBundles:1, totalBytes:bytes.length,
        readyBytes:bytes.length, networkBytes:bytes.length - 9});
    const result = new Uint8Array(bytes.length);
    store.read('wind-assets/' + hash + '.bundle', 0, result);
    assert.deepEqual(result, new Uint8Array(bytes));
    second.release();
    store.dispose();
});

test('Range fallback discards a refused, ignored, mismatched or damaged prefix', async t => {
    const bytes = Buffer.from('original bytes');
    const hash = createHash('sha256').update(bytes).digest('hex');
    const list = new URL('https://test.invalid/catalogs.list'), name = 'level.catalog';
    const catalog = catalogBytes({version:1, package:'level', startup:[], resources:[],
        bundles:[{name:'chapter', hash, length:bytes.length, dependencies:[]}]});
    for (const mode of ['refused', 'ignored', 'mismatched', 'damaged']) await t.test(mode, async () => {
        const starts = [], entries = new Map();
        const part = list.origin + '/.wind-assets/' + hash + '.bundle.part';
        entries.set(part, new Response(mode === 'damaged' ? 'BAD' : 'ori'));
        const cache = {open:async () => ({
            match:async key => entries.get(key.href)?.clone(),
            put:async (key, response) => entries.set(key.href, response),
            delete:async key => entries.delete(key.href)
        })};
        const store = await openBrowserAssets(list, async (url, options) => {
            if (url.href === list.href) return new Response(listBytesOf(name));
            if (url.pathname.endsWith('.catalog')) return new Response(catalog);
            const range = options.headers?.Range;
            starts.push(range);
            if (!range || mode === 'ignored') return new Response(bytes);
            if (mode === 'refused') return new Response(null, {status:416});
            const offset = mode === 'mismatched' ? 4 : 3;
            return new Response(bytes.subarray(offset), {status:206, headers:{
                'Content-Range':'bytes ' + offset + '-' + (bytes.length - 1) + '/' + bytes.length
            }});
        }, cache);
        const lease = store.retain('wind-assets/' + name, 'chapter');
        try {
            await lease.ready;
            assert.deepEqual(starts, mode === 'ignored' ? ['bytes=3-'] : ['bytes=3-', undefined]);
            assert.equal(entries.has(part), false);
            assert.equal(lease.progress.readyBytes, bytes.length);
            assert.equal(lease.progress.networkBytes, bytes.length + (mode === 'damaged' ? bytes.length - 3 : 0));
        } finally { lease.release(); store.dispose(); }
    });
});

test('browser cache rechecks content, repairs damaged bundles and refuses corrupt offline bytes', async () => {
    const bytes = Buffer.from('test bundle payload');
    const hash = createHash('sha256').update(bytes).digest('hex');
    const catalog = {version:1, package:'sample', startup:['boot'], resources:[],
        bundles:[{name:'boot', hash, length:bytes.length, dependencies:[]}]};
    const list = new URL('https://test.invalid/catalogs.list');
    const entries = new Map();
    const key = new URL('/.wind-assets/' + hash + '.bundle', list).href;
    let downloads = 0, offline = false, broken = false;
    const cache = {open:async () => ({
        match:async key => entries.get(key.href)?.clone(),
        put:async (key, response) => entries.set(key.href, response),
        delete:async key => entries.delete(key.href)
    })};
    async function open() {
        const store = await openBrowserAssets(list, async (url, options) => {
            if (offline) throw new Error('offline');
            if (url.href === list.href) return new Response(listBytesOf('sample.catalog'));
            if (url.pathname.endsWith('.catalog')) return broken ? new Response('{') : new Response(catalogBytes(catalog));
            if (downloads === 1 || downloads === 2) assert.equal(options.cache, 'reload');
            downloads++;
            return new Response(bytes);
        }, cache);
        const result = Buffer.alloc(bytes.length);
        store.read('wind-assets/' + hash + '.bundle', 0, result);
        assert.deepEqual(result, bytes);
        store.dispose();
    }
    await open();
    await open();
    assert.equal(downloads, 1);
    broken = true;
    await open();
    broken = false;
    offline = true;
    await open();
    offline = false;
    entries.set(key, new Response(bytes.subarray(1)));
    await open();
    assert.equal(downloads, 2);
    const damaged = Buffer.from(bytes);
    damaged[0] ^= 1;
    entries.set(key, new Response(damaged));
    await open();
    assert.equal(downloads, 3);
    offline = true;
    await open();
    entries.set(key, new Response(damaged));
    await assert.rejects(open(), /offline/);
    assert.equal(entries.has(key), false);
    offline = false;
    await open();
    assert.equal(downloads, 4);
});

test('a restored device-specific texture covers its source bundle without a network read', async () => {
    const url = new URL('https://game.invalid/catalogs.list');
    const bytes = Buffer.from('sixteenByteBlock');
    const blob = createHash('sha256').update(bytes).digest();
    const mip = Buffer.alloc(24);
    mip.writeInt32LE(4, 0); mip.writeInt32LE(4, 4); mip.writeInt32LE(16, 16); mip.writeInt32LE(16, 20);
    const catalog = catalogBytes({version:1, package:'art', startup:['hero'],
        bundles:[{name:'hero', hash:blob.toString('hex'), length:bytes.length, dependencies:[]}],
        resources:[{id:'hero', bundle:'hero', dependencies:[], texture:'bc3', blob, mip},
            {id:'cropped', bundle:'hero', dependencies:['hero'], atlas:'hero'}]});
    const count = Buffer.from([1,0,0,0]);
    const key = createHash('sha256').update('WindEngine/texture-decoder-v1').update(blob)
        .update(['bc3','premultiplied','linear','rgba8888'].join('\0')).update(count).update(mip).digest('hex');
    let hits = 0, releases = 0, downloads = 0;
    for (const supported of ['rgba8888','bc3']) {
        const store = await openBrowserAssets(url, async file => {
            if (file.pathname.endsWith('.list')) return new Response(listBytesOf('art.catalog'));
            if (file.pathname.endsWith('.catalog')) return new Response(catalog);
            downloads++;
            return new Response(bytes);
        }, null, 'test', (_, keys) => {
            if (keys.length) {assert.deepEqual(keys, [{key,length:64}]); hits++;}
            return {ready:Promise.resolve(new Set(keys.map(k => k.key))), release:() => releases++};
        }, format => format === supported);
        store.dispose();
        assert.equal(downloads, supported === 'bc3' ? 1 : 0);
    }
    assert.equal(hits,1);
    assert.equal(releases,2);
});

test('gallery downloads video on demand and releases it when the lesson closes', async () => {
    const media = 'UiGallery.Media.catalog';
    const list = new URL('https://test.invalid/wind-assets/catalogs.list');
    const bytes = Buffer.from('simulated video bundle');
    const hash = createHash('sha256').update(bytes).digest('hex');
    const catalog = catalogBytes({version:1, package:'ui.gallery.media', startup:[],
        bundles:[{name:'video', hash, length:bytes.length, dependencies:[]}],
        resources:[{id:'PreviewClip', bundle:'video', dependencies:[]}]});
    let requests = 0, gate;
    const store = await openBrowserAssets(list, async (url, {signal} = {}) => {
        if (url.href === list.href) return new Response(listBytesOf(media));
        if (url.pathname.endsWith(media)) return new Response(catalog);
        assert.ok(url.pathname.endsWith(hash + '.bundle'));
        requests++;
        const current = gate = Promise.withResolvers();
        signal.addEventListener('abort', () => current.reject(signal.reason), {once:true});
        await current.promise;
        return new Response(bytes);
    });
    const gallery = {};
    const dispose = bindGalleryVideoBundle({retainBundle:store.retain}, gallery);
    const target = new Uint8Array(bytes.length);
    const read = () => store.read('wind-assets/' + hash + '.bundle', 0, target);
    try {
        assert.equal(requests, 0);
        const first = gallery.prepareVideoBundle(1);
        await new Promise(resolve => setImmediate(resolve));
        assert.equal(requests, 1);
        assert.throws(read, /not been prepared/);
        gallery.releaseVideoBundle(1);
        assert.match(await first, /AbortError/);

        const failed = gallery.prepareVideoBundle(2);
        await new Promise(resolve => setImmediate(resolve));
        gate.reject(new Error('offline'));
        assert.match(await failed, /offline/);

        const retry = gallery.prepareVideoBundle(3);
        await new Promise(resolve => setImmediate(resolve));
        assert.throws(read, /not been prepared/);
        gate.resolve();
        assert.equal(await retry, '');
        read();
        assert.deepEqual(target, new Uint8Array(bytes));
        gallery.releaseVideoBundle(3);
        assert.throws(read, /not been prepared/);
    } finally {
        dispose();
        store.dispose();
    }
});


test('browser texture cache matches the new Basis targets and retains UASTC alpha', async () => {
    const url = new URL('https://game.invalid/catalogs.list');
    const bytes = Buffer.from('test basis source');
    const blob = createHash('sha256').update(bytes).digest();
    const mip = Buffer.alloc(24);
    mip.writeInt32LE(5, 0); mip.writeInt32LE(7, 4); mip.writeInt32LE(bytes.length, 16);
    const fixtures = new URL('../WindEngine.Tests/Fixtures/basis-selection.json', import.meta.url);
    const cases = JSON.parse(await readFile(fixtures, 'utf8'));
    for (const [texture, alpha, supported, target, length] of cases) {
        const catalog = catalogBytes({version:1, package:'art', startup:['hero'],
            bundles:[{name:'hero', hash:blob.toString('hex'), length:bytes.length, dependencies:[]}],
            resources:[{id:'hero', bundle:'hero', dependencies:[], texture, alpha, blob, mip}]});
        const key = createHash('sha256').update('WindEngine/texture-decoder-v1').update(blob)
            .update([texture,alpha,'linear',target].join('\0')).update(Buffer.from([1,0,0,0])).update(mip).digest('hex');
        let checked = false;
        const store = await openBrowserAssets(url, async file => {
            if (file.pathname.endsWith('.list')) return new Response(listBytesOf('art.catalog'));
            if (file.pathname.endsWith('.catalog')) return new Response(catalog);
            return new Response(bytes);
        }, null, 'test', (_, keys) => {
            assert.deepEqual(keys, [{key, length}]);
            checked = true;
            return {ready: Promise.resolve(), release() {}};
        }, encoding => supported.split(' ').includes(encoding));
        assert.ok(checked);
        store.dispose();
    }
});

test('WindCat5 keeps conditions on each source under one address', () => {
    const bytes = catalogBytes({typed:true, version:1, package:'game', startup:[], bundles:[],
        resources:[{id:'Logo', bundle:'jp', dependencies:['Sheet']}]});
    const [record] = readCatalog(bytes).resources;
    assert.equal(record.id, 'Logo');
    assert.equal(record.variants.length, 1);
    const [source] = record.variants;
    assert.deepEqual([source.locale, source.scale, source.quality, source.bundle], ['ja', 2, 'high', 'jp']);
    assert.deepEqual(source.dependencies, ['Sheet']);
    assert.throws(() => readCatalog(bytes.subarray(0, -1)));
});
