import test from 'node:test';
import assert from 'node:assert/strict';
import {openGameStorage} from '../../src/platforms/WindEngine.Platforms.Web/web/wind-storage.mjs';

test('small saves survive an immediate close, ignore obsolete keys and isolate neighbouring games', async () => {
    const entries = new Map([['game:graphics', 'auto']]);
    const journal = {
        get length() { return entries.size; },
        key: i => Array.from(entries.keys())[i],
        getItem: key => entries.get(key) ?? null,
        setItem: (key, value) => entries.set(key, value),
        removeItem: key => entries.delete(key),
    };
    const first = await openGameStorage('game', null, null, journal);
    assert.equal(first.read('graphics'), null);
    first.write('settings/graphics', 's:OpenGL');
    first.write('settings/userdata/hero', 's:preference');
    first.write('userdata/hero', 'loadout');
    first.close();
    const second = await openGameStorage('game', null, null, journal);
    const neighbour = await openGameStorage('game-2', null, null, journal);
    assert.equal(second.read('settings/graphics'), 's:OpenGL');
    assert.equal(second.read('settings/userdata/hero'), 's:preference');
    assert.equal(second.read('userdata/hero'), 'loadout');
    assert.equal(neighbour.read('settings/graphics'), null);
    assert.equal(neighbour.read('userdata/hero'), null);
    assert.equal(entries.get('game:graphics'), 'auto');
    second.close();
    neighbour.close();
});
