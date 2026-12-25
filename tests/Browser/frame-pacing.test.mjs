import test from 'node:test';
import assert from 'node:assert/strict';
import { createBrowserSurface } from '../../src/platforms/WindEngine.Platforms.Web/web/wind-surface.mjs';

test('display timing replaces the timer once, ignores stale callbacks and resets on resume', async (t) => {
    const previous = globalThis.window;
    t.after(() => { globalThis.window = previous; });
    const timers = new Map(), frames = new Map();
    let id = 0, enabled = false;
    globalThis.window = {
        setTimeout: callback => { timers.set(id, callback); return id++; },
        clearTimeout: token => timers.delete(token),
        requestAnimationFrame: callback => { frames.set(id, callback); return id++; },
        cancelAnimationFrame: token => frames.delete(token),
    };
    const pop = jobs => {
        assert.equal(jobs.size, 1);
        const [key, callback] = jobs.entries().next().value;
        jobs.delete(key);
        return callback;
    };
    const surface = createBrowserSurface();
    const deltas = [];
    const start = () => surface.startRuntimeLoop({
        invokeMethodAsync(method, delta) {
            assert.equal(method, 'Frame');
            deltas.push(delta);
            return true;
        },
    }, 60, () => enabled);
    start();
    start(); // token zero must also be cancelled
    assert.equal(frames.size, 0);
    enabled = true;
    await pop(timers)();
    assert.equal(timers.size, 0);
    await pop(frames)(100);
    await pop(frames)(108);
    surface.resetRuntimeClock();
    await pop(frames)(5000);
    assert.deepEqual(deltas.slice(1), [0, .008, 0]);
    const pending = pop(frames)(5010);
    assert.equal(frames.size, 0);
    start();
    await pending;
    assert.equal(frames.size, 1);
    surface.stopRuntimeLoop();
    assert.equal(frames.size + timers.size, 0);
});
