import test from 'node:test';
import assert from 'node:assert/strict';
import { createBrowserInteraction } from '../../src/platforms/WindEngine.Platforms.Web/web/wind-interaction.mjs';
import { createBrowserSurface } from '../../src/platforms/WindEngine.Platforms.Web/web/wind-surface.mjs';

test('clipboard interactions return the completed browser write result', async t => {
    const navigator = {};
    t.mock.method(globalThis, 'navigator', () => navigator, { getter: true });
    const clipboard = createBrowserSurface(() => {}).clipboard;
    let finish;
    const interaction = createBrowserInteraction((id, status) => finish({ id, status }), clipboard.setText);
    function copy(id) {
        return new Promise(resolve => {
            finish = resolve;
            interaction.begin(id, 'clipboard', '甲', '', new Uint8Array());
        });
    }

    assert.deepEqual(await copy(1), { id: 1, status: 0 });
    let accept;
    navigator.clipboard = { writeText: text => {
        assert.equal(text, '甲');
        return new Promise(resolve => { accept = resolve; });
    } };
    let completed = false;
    const pending = copy(2).then(result => { completed = true; return result; });
    await new Promise(resolve => setImmediate(resolve));
    assert.equal(completed, false);
    accept();
    assert.deepEqual(await pending, { id: 2, status: 1 });

    navigator.clipboard.writeText = async () => { throw new DOMException('Denied', 'NotAllowedError'); };
    assert.deepEqual(await copy(3), { id: 3, status: 0 });
    interaction.dispose();
});

test('paste keeps the original editor and selection while the browser reads the clipboard', async t => {
    const rect = { left: 0, top: 0, right: 800, bottom: 600, width: 800, height: 600 };
    const element = () => Object.assign(new EventTarget(), {
        style: {},
        getBoundingClientRect: () => rect,
        appendChild() {},
        insertAdjacentElement() {},
        setAttribute() {},
        setSelectionRange(start, end, direction) {
            Object.assign(this, { selectionStart: start, selectionEnd: end, selectionDirection: direction });
        },
        focus() {},
        remove() {},
    });
    let ime;
    const document = Object.assign(new EventTarget(), { createElement: element, documentElement: element() });
    const window = Object.assign(new EventTarget(), {
        setTimeout, setInterval: () => 0, clearInterval,
        requestAnimationFrame: () => 0,
        getComputedStyle: () => ({ paddingLeft: '0', paddingRight: '0', paddingTop: '0', paddingBottom: '0' }),
    });
    for (const [key, value] of Object.entries({ window, document })) {
        Object.defineProperty(globalThis, key, { configurable: true, value });
    }
    const reads = [];
    t.mock.method(globalThis, 'navigator', () => ({
        clipboard: { readText: () => new Promise(resolve => reads.push(resolve)) },
    }), { getter: true });
    const calls = [];
    const host = { invokeMethodAsync: async (name, ...args) => calls.push([name, ...args]) };
    const surface = createBrowserSurface(() => {});
    const canvas = element();
    const stage = element();
    stage.appendChild = value => { ime ??= value; };
    t.after(() => {
        surface.dispose();
        delete globalThis.window;
        delete globalThis.document;
    });
    surface.initialize(canvas, stage, host, true);
    const state = { text: '甲乙', selectionAnchor: 1, selectionCaret: 2, multiline: true };
    const setInput = next => surface.setTextInputEnabled(true, next);

    function read() {
        const key = Object.assign(new Event('keydown', { cancelable: true }), { key: 'v', ctrlKey: true });
        ime.dispatchEvent(key);
        return reads.shift();
    }

    async function resolve(readClipboard, value) {
        readClipboard(value);
        await Promise.resolve();
        await new Promise(done => setTimeout(done, 0));
    }

    setInput(state);
    let finish = read();
    setInput({ ...state, selectionAnchor: 0 });
    await resolve(finish, '选区已变');
    assert.deepEqual(calls, []);

    setInput(state);
    finish = read();
    surface.setTextInputEnabled(false, state);
    setInput(state);
    await resolve(finish, '另一个输入框');
    assert.deepEqual(calls, []);

    const older = read();
    finish = read();
    await resolve(older, '旧请求');
    assert.deepEqual(calls, []);

    setInput({ ...state, caretRectangle: { x: 10, y: 20, width: 1, height: 18 } });
    await resolve(finish, '异步粘贴');
    assert.deepEqual(calls.splice(0), [
        ['DispatchClipboardPaste', '异步粘贴', '甲乙', 1, 2, true],
    ]);

    finish = read();
    window.dispatchEvent(Object.assign(new Event('paste', { cancelable: true }), {
        clipboardData: { getData: () => '原生粘贴' },
    }));
    await resolve(finish, '备用读取');
    assert.deepEqual(calls.splice(0), [
        ['DispatchClipboardPaste', '原生粘贴', '甲乙', 1, 2, true],
    ]);

    surface.setTextInputEnabled(false, state);
    finish = read();
    await resolve(finish, '游戏粘贴');
    assert.deepEqual(calls, [
        ['DispatchClipboardPaste', '游戏粘贴', '', 0, 0, false],
    ]);
});
