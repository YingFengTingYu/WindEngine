import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { stripTypeScriptTypes } from 'node:module';
import { runInNewContext } from 'node:vm';

// 执行生产 ArkTS 控制器；仅替换系统模块，不复制调度和生命周期实现。
const source = stripTypeScriptTypes(readFileSync(new URL('../../src/platforms/WindEngine.Platforms.OpenHarmony/arkts/HarmonySpeech.ets', import.meta.url), 'utf8')
    .replace(/^import .*;\n/gm, '').replace(/^export /gm, '')) + '\nglobalThis.Controller = HarmonySpeech;';
const tick = () => new Promise(resolve => setImmediate(resolve));
const voice = (language = 'zh-CN', person = 13, status = 'INSTALLED') => ({ language, person, status,
    style: 'interaction-broadcast', description: `${language} ${person}`, gender: 'Female' });

function fixture({ api = 26, supported = true, catalog = [voice()], create } = {}) {
    const engines = [], requests = [], reports = [], catalogs = [];
    let callback;
    function makeEngine() {
        const engine = { spoken: [], stops: 0, shutdowns: 0,
            setListener(listener) { this.listener = listener; },
            speak(text, settings) { this.spoken.push({ text, settings }); },
            stop() { this.stops++; }, shutdown() { this.shutdowns++; },
            async listVoices(query) { assert.equal(query.online, 1); return catalog; } };
        engines.push(engine);
        return engine;
    }
    const context = {
        textToSpeech: {
            async listVoices(query) { assert.equal(query.online, 1); return catalog; },
            createEngine(params) { requests.push(params); return create ? create(params, makeEngine) : Promise.resolve(makeEngine()); }
        },
        deviceInfo: { sdkApiVersion: api }, canIUse: () => supported,
        hilog: { warn() {}, info() {} }, setTimeout, clearTimeout,
        entry: {
            speechVoices(json) { catalogs.push(JSON.parse(json)); },
            speechCompleted(...args) { reports.push(args); } }
    };
    runInNewContext(source, context);
    const controller = new context.Controller(context.entry);
    callback = controller.dispatch.bind(controller);
    controller.attach();
    controller.setForeground(true);
    return { controller, engines, requests, reports, catalogs, makeEngine,
        speak(request = '1', language = 'zh-CN', owner = 1, voiceId = '', volume = 70, rate = 0) {
            callback(owner, 1, request, '<speak>literal & text</speak>', language, voiceId, volume, rate);
        }, command(command, owner = 1) { callback(owner, command, '0', '', '', '', 0, 0); } };
}

test('catalog lists installed offline voices only and preserves language and stable IDs', async () => {
    const f = fixture({ catalog: [voice(), voice(), voice('en-US', 8), voice('zh-CN', 21, 'GA'), voice('zh-CN', 99, 'EOM')] });
    await tick();
    assert.equal(f.requests.length, 0);
    assert.deepEqual(f.catalogs.at(-1).map(v => [v.id, v.language]), [
        ['zh-CN:13:interaction-broadcast', 'zh-CN'], ['en-US:8:interaction-broadcast', 'en-US']]);
    f.controller.detach();
});

test('missing system capability leaves catalog empty without creating an engine', async () => {
    const f = fixture({ supported: false });
    await tick();
    assert.deepEqual(f.catalogs.at(-1), []);
    assert.equal(f.requests.length, 0);
    f.controller.detach();
});

test('legacy catalog validates availability without downloading and releases probe engines', async () => {
    // 旧系统缺少 status 字段，而不是声称音色已安装。
    const catalog = [voice(), voice('en-US', 8)];
    catalog.forEach(v => delete v.status);
    const legacy = fixture({ api: 13, catalog,
        create: (params, make) => params.person === 8 ? Promise.reject(new Error('not installed')) : Promise.resolve(make()) });
    await tick();
    assert.equal(legacy.catalogs.at(-1).length, 1);
    assert.ok(legacy.requests.every(p => p.online === 1));
    assert.ok(legacy.engines.every(e => e.shutdowns === 1));
    legacy.controller.detach();
});

test('speaker settings use offline engine, plain text and wait for playback completion', async () => {
    const f = fixture();
    await tick();
    f.speak('7', 'zh-CN', 1, '', 60, 10);
    await tick();
    const e = f.engines[0];
    assert.equal(f.requests[0].online, 1);
    assert.equal(e.spoken[0].text, '＜speak＞literal ＆ text＜/speak＞');
    assert.equal(e.spoken[0].settings.extraParams.volume, 0.6);
    assert.equal(e.spoken[0].settings.extraParams.speed, 2);
    e.listener.onComplete('wind1r7', { type: 0 });
    assert.deepEqual(f.reports, []);
    e.listener.onComplete('wind1r7', { type: 1 });
    assert.deepEqual(f.reports, [[1, '7', 1]]);
    f.controller.detach();
});

test('stop during engine creation drops speech and releases the late engine', async () => {
    let finish;
    const f = fixture({ create: (_, make) => new Promise(resolve => { finish = () => resolve(make()); }) });
    await tick();
    f.speak();
    f.command(2);
    finish();
    await tick();
    assert.equal(f.engines[0].spoken.length, 0);
    assert.equal(f.engines[0].shutdowns, 1);
    f.controller.detach();
});

test('voice changes are serialized and old callbacks cannot finish the new request', async () => {
    const f = fixture({ catalog: [voice(), voice('en-US', 8)] });
    await tick();
    f.speak('1');
    await tick();
    const old = f.engines[0];
    f.speak('2', 'en');
    await tick();
    old.listener.onComplete('wind1r1', { type: 1 });
    assert.deepEqual(f.reports, []);
    assert.equal(old.shutdowns, 1);
    f.engines[1].listener.onComplete('wind1r2', { type: 1 });
    assert.deepEqual(f.reports, [[1, '2', 1]]);
    f.controller.detach();
});

test('background and disposal discard work and old owners cannot stop a new session', async () => {
    const f = fixture();
    await tick();
    f.speak('1', 'zh-CN', 2);
    await tick();
    const e = f.engines[0];
    const stops = e.stops;
    f.command(3, 1);
    assert.equal(e.stops, stops);
    assert.equal(e.shutdowns, 0);
    f.controller.setForeground(false);
    f.speak('2', 'zh-CN', 2);
    await tick();
    assert.equal(e.spoken.length, 1);
    f.controller.detach();
    e.listener.onComplete('wind2r1', { type: 1 });
    assert.deepEqual(f.reports, [[2, '2', 1]]);
    assert.equal(e.shutdowns, 1);
});

test('engine failures are reported and unsupported languages do not use an unrelated voice', async () => {
    const f = fixture({ create: () => Promise.reject(new Error('busy')) });
    await tick();
    f.speak('1');
    await tick();
    f.speak('2', 'es');
    await tick();
    assert.deepEqual(f.reports, [[1, '1', 0], [1, '2', 0]]);
    assert.equal(f.requests.length, 1);
    f.controller.detach();
});
