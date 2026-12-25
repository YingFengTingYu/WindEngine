import { test } from 'node:test';
import assert from 'node:assert/strict';
import { createBrowserHost } from '../../src/platforms/WindEngine.Platforms.Web/web/wind-browser.mjs';
import { browserBackend, GraphicsUnavailable, initializeBrowserGraphics } from '../../src/platforms/WindEngine.Platforms.Web/web/wind-graphics.mjs';

test('browser Auto and explicit selections are validated before opening storage', async () => {
    assert.equal(browserBackend(), 'auto');
    for (const value of ['Auto', 'WebGL', 'WebGPU']) assert.equal(browserBackend(value), value.toLowerCase());
    await assert.rejects(createBrowserHost({ canvas: {}, backend: 'Vulkan', settingsKey: 'test' }), RangeError);
});

function fixture({ bound = false, failure, cleanup, noGl = false } = {}) {
    const attempts = [];
    const replacement = {};
    const canvas = {
        cloneNode() { return replacement; },
        replaceWith(next) { assert.equal(next, replacement); attempts.push('replace'); },
    };
    const createGpu = () => ({
        hasCanvasContext: bound,
        async initialize(element) {
            assert.equal(element, canvas);
            attempts.push('webgpu');
            if (failure) throw failure;
        },
        dispose() { attempts.push('dispose'); if (cleanup) throw cleanup; },
    });
    function initialize(element, external) {
        if (!external) {
            attempts.push('webgl');
            if (noGl) throw new GraphicsUnavailable('No WebGL');
        }
        return { width: 640, height: 480 };
    }
    return { attempts, canvas, replacement,
        start: (mode = 'auto', saved) => initializeBrowserGraphics(canvas, mode, saved, createGpu, initialize) };
}

test('Auto attempts WebGPU first, honors only valid saved preferences and tries each API once', async () => {
    const normal = fixture();
    assert.equal((await normal.start('auto', 's:Vulkan')).backend, 'webgpu');
    assert.deepEqual(normal.attempts, ['webgpu']);
    const saved = fixture();
    assert.equal((await saved.start('auto', 's:WebGL')).backend, 'webgl');
    assert.deepEqual(saved.attempts, ['webgl']);
    const stale = fixture({ noGl: true });
    assert.equal((await stale.start('auto', 's:webgl')).backend, 'webgpu');
    assert.deepEqual(stale.attempts, ['webgl', 'webgpu']);
});

test('async device failures release the attempt before WebGL, replacing only a bound canvas', async () => {
    for (const bound of [false, true]) {
        const f = fixture({ bound, failure: new GraphicsUnavailable('GPU') });
        const result = await f.start();
        assert.equal(result.canvas, bound ? f.replacement : f.canvas);
        assert.equal(result.backend, 'webgl');
        assert.deepEqual(f.attempts, ['webgpu', 'dispose', ...(bound ? ['replace'] : []), 'webgl']);
    }
});

test('explicit requests, program errors and cleanup failures cannot retry another API', async () => {
    const failure = new GraphicsUnavailable('GPU');
    const explicit = fixture({ failure });
    await assert.rejects(explicit.start('webgpu', 's:WebGL'), error => error === failure);
    assert.deepEqual(explicit.attempts, ['webgpu', 'dispose']);
    const gl = fixture({ noGl: true });
    await assert.rejects(gl.start('webgl'), GraphicsUnavailable);
    assert.deepEqual(gl.attempts, ['webgl']);
    const program = fixture({ failure: new TypeError() });
    await assert.rejects(program.start(), TypeError);
    assert.deepEqual(program.attempts, ['webgpu', 'dispose']);
    const cleanup = fixture({ failure, cleanup: new Error('dispose') });
    await assert.rejects(cleanup.start(), AggregateError);
    assert.deepEqual(cleanup.attempts, ['webgpu', 'dispose']);
    const exhausted = fixture({ failure, noGl: true });
    await assert.rejects(exhausted.start(), error => error.errors.length === 2 && error.errors[0] === failure);
});
