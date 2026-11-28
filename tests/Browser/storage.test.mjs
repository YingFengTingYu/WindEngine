import test from 'node:test';
import assert from 'node:assert/strict';
import {openGameStorage} from '../../src/platforms/WindEngine.Platforms.Web/web/wind-storage.mjs';

test('small saves survive an immediate close, keep legacy settings and isolate neighbouring games', async () => {
    const entries = new Map([['game:graphics', 'auto']]);
    const journal = {
        get length() { return entries.size; },
        key: i => Array.from(entries.keys())[i],
        getItem: key => entries.get(key) ?? null,
        setItem: (key, value) => entries.set(key, value),
        removeItem: key => entries.delete(key),
    };
    const first = await openGameStorage('game', null, null, journal);
    assert.equal(first.read('graphics'), 'auto');
    first.write('userdata/hero', 'loadout');
    first.close();
    const second = await openGameStorage('game', null, null, journal);
    const neighbour = await openGameStorage('game-2', null, null, journal);
    assert.equal(second.read('userdata/hero'), 'loadout');
    assert.equal(neighbour.read('userdata/hero'), null);
    assert.equal(entries.get('game:graphics'), 'auto');
    second.close();
    neighbour.close();
});
