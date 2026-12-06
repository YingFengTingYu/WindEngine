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
