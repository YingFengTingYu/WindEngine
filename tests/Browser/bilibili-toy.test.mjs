import test from 'node:test';
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { ToyClient } from '../../src/platforms/WindEngine.Platforms.BilibiliToy/web/wind-toy.mjs';
import { createToyBridge } from '../../src/platforms/WindEngine.Platforms.BilibiliToy/web/wind-toy-bridge.mjs';
import { bindSafeArea } from '../../src/platforms/WindEngine.Platforms.BilibiliToy/web/wind-browser.mjs';
import { openGameStorage, optionalStorage } from '../../src/platforms/WindEngine.Platforms.BilibiliToy/web/wind-storage.mjs';
import { GraphicsUnavailable, initializeBrowserGraphics } from '../../src/platforms/WindEngine.Platforms.BilibiliToy/web/wind-graphics.mjs';
import { toyDestination } from '../../src/platforms/WindEngine.Platforms.BilibiliToy/web/wind-interaction.mjs';
import { createMicrophone } from '../../src/platforms/WindEngine.Platforms.BilibiliToy/web/wind-microphone.mjs';

const fixture = methods => new ToyClient({ isSupport: async () => true, ...methods });

test('SDK is optional and missing capabilities never trigger calls', async () => {
    assert.equal(await new ToyClient(null).supports('getCloudStorage'), false);
    let calls = 0;
    const client = fixture({ isSupport: async () => false, submitScore() { calls++; } });
    await assert.rejects(client.submit(1, 0), { type: 'unsupported' });
    assert.equal(calls, 0);
});

test('author relationship requires an explicit SDK boolean on success', async () => {
    const check = response => fixture({ getAuthorRelation: async () => response }).isFollowingAuthor();
    for (const isFollowing of [true, false])
        assert.equal(await check({ status: 'ok', data: { isFollowing } }), isFollowing);
    for (const status of ['unauthorized', 'unsupported', 'unavailable'])
        await assert.rejects(check({ status, data: { isFollowing: true } }), { type: status });
    for (const isFollowing of [1, 'true', {}, null, undefined])
        await assert.rejects(check({ status: 'ok', data: { isFollowing } }), { type: 'invalid_param' });
    await assert.rejects(new ToyClient(null).isFollowingAuthor(), { type: 'unsupported' });
    await assert.rejects(check(null), { type: 'unavailable' });
});

test('validate storage keys, UTF-8 byte length, board and signed score range', async () => {
    let written;
    const client = fixture({
        setCloudStorage: async value => { written = value; },
        submitScore: async ({ score }) => ({ score })
    });
    await client.write('stage_1', '前'.repeat(341));
    assert.equal(written.stage_1.length, 341);
    for (const key of ['', '__id', 'a.b', 'x'.repeat(129)])
        await assert.rejects(client.read(key), { type: 'invalid_param' });
    await assert.rejects(client.write('a', '前'.repeat(342)), { type: 'invalid_param' });
    assert.equal(await client.submit(5, -16777216), -16777216);
    assert.equal(await client.submit(1, 16777215), 16777215);
    for (const [board, score] of [[0, 1], [6, 2], [1, 16777216], [1, -16777217], [1, 1.5]])
        await assert.rejects(client.submit(board, score), { type: 'invalid_param' });
});

test('concurrent ranking reads share a request, preserve zero and refresh after a submission', async () => {
    let calls = 0;
    const client = fixture({
        getRankList: async () => { calls++; return [{ rank: 1, score: 0, nickname: '甲' }]; },
        getMyRank: async ({ period }) => ({ ranked: period === 'week', rank: 1, score: 0 }),
        submitScore: async ({ score }) => ({ score })
    });
    const results = await Promise.all([client.leaderboard(1), client.leaderboard(1)]);
    assert.equal(results[0].mine, null);
    assert.equal(calls, 1);
    assert.equal((await client.leaderboard(1, 'week')).mine.score, 0);
    assert.equal((await client.leaderboard(1)).list[0].nickname, '甲');
    assert.equal(calls, 2);
    await client.submit(1, 100);
    await client.leaderboard(1);
    assert.equal(calls, 3);
});

test('public ranks survive sign-out and refused score submission', async () => {
    const client = fixture({
        getRankList: async () => [{ rank: 1, score: 94, nickname: '乙' }],
        getMyRank: async () => { throw { type: 'not_logged_in' }; },
        submitScore: async () => { throw { type: 'user_denied' }; }
    });
    const { list, mine } = await client.leaderboard(1);
    assert.equal(list[0].score, 94);
    assert.equal(mine, null);
    await assert.rejects(client.submit(1, 94), { type: 'user_denied' });
});

test('307044 backs off across SDK operations without polling', async context => {
    let attempts = 0, time = 0;
    context.mock.method(Date, 'now', () => time);
    const client = fixture({
        submitScore: async () => { attempts++; throw { type: 'http_error', code: 307044 }; },
        getCloudStorage: async () => { attempts++; return {}; }
    });
    for (const delay of [2000, 4000, 8000]) {
        await assert.rejects(client.submit(1, 94), { type: 'rate_limited' });
        time += delay - 1;
        await assert.rejects(client.read('best'), { type: 'rate_limited' });
        time++;
    }
    assert.equal(attempts, 3);
    assert.equal(await client.read('best'), null);
});

test('identity uses fresh SDK profiles, never the follower bit or a cached author grant', async () => {
    let visitor = {nickname:'访客'};
    const client = fixture({
        getAuthorProfile: async () => ({status:'ok', data:{nickname:'作者', avatar:'//i0.hdslb.com/bfs/face/one.jpg'}}),
        getUserProfile: async () => visitor,
    });
    assert.equal(await client.isCurrentUserAuthor(), false);
    visitor = {nickname:'作者', avatar:'https://i1.hdslb.com/bfs/face/one.jpg@120w_120h'};
    assert.equal(await client.isCurrentUserAuthor(), true);
    visitor.avatar = '//i0.hdslb.com/bfs/face/two.jpg';
    assert.equal(await client.isCurrentUserAuthor(), false);
    visitor = {nickname:'作者 '};
    assert.equal(await client.isCurrentUserAuthor(), false);
    visitor = {nickname:''};
    await assert.rejects(client.isCurrentUserAuthor(), {type:'invalid_param'});
    for (const response of [{status:'unauthorized'}, {status:'ok',data:{}}, null]) {
        await assert.rejects(fixture({
            getAuthorProfile: async () => response, getUserProfile: async () => ({nickname:'作者'})
        }).isCurrentUserAuthor());
    }
    await assert.rejects(fixture({
        getUserProfile: async () => {throw {type:'user_denied'};},
        getAuthorProfile: async () => ({status:'ok', data:{nickname:'作者'}})
    }).isCurrentUserAuthor(), {type:'user_denied'});
});

test('every managed Toy import has a Bootsharp adapter with the same arity', async () => {
    const source = await readFile(new URL('../../src/platforms/WindEngine.Platforms.BilibiliToy/IToyBridge.cs', import.meta.url), 'utf8');
    const bridge = createToyBridge();
    const signatures = [...source.matchAll(/Task(?:<\w+>)? (\w+)\(([^)]*)\);/g)];
    const declared = signatures.map(([, name, parameters]) => [
        name[0].toLowerCase() + name.slice(1), parameters ? parameters.split(',').length : 0
    ]);
    assert.deepEqual(Object.fromEntries(declared), Object.fromEntries(Object.entries(bridge).map(([k,v]) => [k,v.length])));
});

test('cloud and shared storage use different, validated SDK signatures', async () => {
    const calls = [], id = 'st_7f3a9c2e8b1d4g5h';
    const bridge = createToyBridge(fixture({
        getSharedStorage: async (...args) => {calls.push(args); return {best: '42'};},
        setSharedStorage: async (...args) => {calls.push(args);},
        removeSharedStorage: async (...args) => {calls.push(args);},
        getCloudStorage: async (...args) => {calls.push(args); return {best:'2'};},
        removeCloudStorage: async (...args) => {calls.push(args);},
    }));
    await bridge.setSharedStorage(id, '{"best":"42"}');
    assert.equal(await bridge.getSharedStorage(id, '["best"]'), '{"best":"42"}');
    await bridge.removeSharedStorage(id, '["best"]');
    assert.equal(await bridge.getCloudStorage('[]'), '{"best":"2"}');
    await bridge.removeCloudStorage('["best"]');
    await assert.rejects(bridge.getSharedStorage('invalid', '[]'), {type:'invalid_param'});
    await assert.rejects(bridge.removeSharedStorage(id, '[]'), {type:'invalid_param'});
    await assert.rejects(bridge.setSharedStorage(id, '{"bad":123}'), {type:'invalid_param'});
    assert.deepEqual(calls, [[id, {best:'42'}], [id,['best']], [id,['best']], [[]], [['best']]]);
});

test('only an affirmative moderation result can approve an input', async () => {
    for (const [response, expected] of [
        [{status:'ok',passed:true}, 'ok'], [{status:'ok',passed:false}, 'unavailable'],
        [{status:'rejected',passed:false}, 'rejected'], [{status:'unavailable',passed:true}, 'unavailable'],
        [null,'unavailable'],
    ]) {
        const client = fixture({checkInputSafety: async request => {
            assert.deepEqual(request, {text:'留言',scene:'message.1'});
            return response;
        }});
        assert.equal(await client.checkInputSafety('留言','message.1'), expected);
        await assert.rejects(client.checkInputSafety('A','中文'), {type:'invalid_param'});
        await assert.rejects(client.checkInputSafety('前'.repeat(5462)), {type:'invalid_param'});
    }
});

test('initial safe area cannot overwrite a newer rotation or survive disposal', async () => {
    let deliver, resolve, stops = 0;
    const read = new Promise(done => {resolve = done;});
    const client = fixture({
        onContainerChange: f => { deliver = f; return () => {stops++;}; },
        getContainerState: () => read,
    });
    const received = [];
    const off = client.watchSafeArea(area => received.push(area));
    await new Promise(setImmediate);
    const current = {left:52, top:8, right:28, bottom:21};
    deliver({safeArea:current});
    deliver({safeArea:{...current, left:-2}});
    deliver({safeArea:{right:0}});
    resolve({safeArea:{...current, top:12}});
    await new Promise(setImmediate);
    off();
    off();
    deliver({safeArea: current});
    assert.equal(stops,1);
    assert.deepEqual(received,[current]);
});

test('a disposed subscription cannot attach after delayed SDK support', async () => {
    let subscribed = 0;
    const client = fixture({onPageClose: () => { subscribed++; }});
    client.onPageClose(() => {})();
    await new Promise(setImmediate);
    assert.equal(subscribed,0);
});

test('safe area uses CSS pixels, respects a zero inset and restores the original style', () => {
    const values = new Map([['--wind-safe-area-top', ['11px', 'important']]]);
    const style = {
        getPropertyValue: key => values.get(key)?.[0] ?? '',
        getPropertyPriority: key => values.get(key)?.[1] ?? '',
        setProperty(key, value, priority) {
            if (value) values.set(key, [value, priority]);
            else values.delete(key);
        }
    };
    let refreshes = 0, apply, stops = 0;
    const dispose = bindSafeArea({style}, callback => { apply = callback; return () => stops++; }, () => refreshes++);
    apply({top: 52, bottom: 36, left: 0, right: 0});
    assert.equal(style.getPropertyValue('--wind-safe-area-top'), '52px');
    apply({top: 0, bottom: 0, left: 25, right: 10});
    assert.equal(style.getPropertyValue('--wind-safe-area-top'), '0px');
    assert.equal(style.getPropertyValue('--wind-safe-area-left'), '25px');
    dispose();
    dispose();
    apply({top: 10, bottom: 20, left: 0, right: 0});
    assert.equal(refreshes, 2);
    assert.equal(stops, 1);
    assert.deepEqual([...values], [['--wind-safe-area-top', ['11px', 'important']]]);
});

test('denied storage and full quota degrade to a readable session mirror', async () => {
    const denied = () => {throw new DOMException('blocked', 'SecurityError');};
    assert.equal(optionalStorage(denied), null);
    assert.throws(() => optionalStorage(() => { throw new TypeError(); }), TypeError);
    const storage = await openGameStorage('toy.test', null, {open: denied}, {
        length: 0, getItem: () => null,
        setItem() { throw new DOMException('full', 'QuotaExceededError'); }
    });
    storage.write('userdata/save', 'first');
    assert.equal(storage.read('userdata/save'), 'first');
    storage.write('userdata/save', 'second');
    assert.equal(storage.read('userdata/save'), 'second');
    storage.close();
});

test('automatic graphics tries mobile WebGL first, honors a saved preference and only retries device failures', async () => {
    const run = async (saved, glError) => {
        const calls = [];
        const gpu = {async initialize() { calls.push('gpu'); }};
        await initializeBrowserGraphics({}, 'auto', saved, () => gpu, (_, external) => {
            if (external) return;
            calls.push('gl');
            if (glError) throw glError;
        });
        return calls;
    };
    assert.deepEqual(await run(null), ['gl']);
    assert.deepEqual(await run('s:WebGPU'), ['gpu']);
    assert.deepEqual(await run(null, new GraphicsUnavailable()), ['gl','gpu']);
    await assert.rejects(run(null, new TypeError('bug')), TypeError);
});

test('navigation is capability-specific and URLs must match known Bilibili routes', async () => {
    assert.deepEqual(toyDestination('https://www.bilibili.com/video/BV1234567890/?p=3'), {type:'video', id:'BV1234567890'});
    assert.deepEqual(toyDestination('https://space.bilibili.com/723'), {type:'space', id:'723'});
    for (const url of ['broken', 'https://example.org/', 'javascript:void(0)', 'https://www.bilibili.com.example.org/video/BV1',
        'https://me@space.bilibili.com/723', 'https://space.bilibili.com:8888/723'])
        assert.equal(toyDestination(url), null);
    const calls = [];
    const client = fixture({
        isSupport: async name => name === 'navigate.space',
        navigate: async request => {calls.push(request);}
    });
    await client.navigate('space', '723');
    await assert.rejects(client.navigate('live', '123'), {type:'unsupported'});
    assert.deepEqual(calls, [{type:'space', id:'723'}]);
});

test('old App versions can save an image but cannot silently downgrade a video', async () => {
    const calls = [];
    const client = fixture({
        isSupport: async name => name === 'saveImageToAlbum',
        saveImageToAlbum: async request => {calls.push(request); return {localPath:'test'};}
    });
    assert.deepEqual(await client.saveMediaToAlbum({type:'image', base64Data:'AQ=='}), {localPath:'test'});
    await assert.rejects(client.saveMediaToAlbum({type:'video', base64Data:'AQ=='}), {type:'unsupported'});
    assert.deepEqual(calls, [{base64Data:'AQ=='}]);
});

test('closing a microphone before permission returns releases the late SDK stream', async () => {
    const stopped = [], stream = {};
    let finish;
    const microphone = createMicrophone(null, {
        requestMicrophone: () => new Promise(resolve => {finish = resolve;}),
        stopMedia: async value => {stopped.push(value);}
    });
    const opened = microphone.open();
    microphone.close();
    finish(stream);
    assert.equal(await opened, 0);
    assert.deepEqual(stopped, [stream]);
});
