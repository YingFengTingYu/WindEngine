import { test } from 'node:test';
import assert from 'node:assert/strict';
import { getDeviceMemoryMiB } from '../../src/platforms/WindEngine.Platforms.Web/web/wind-browser.mjs';

test('browser RAM hints accept fractional GiB and tolerate unavailable values', () => {
    for (const deviceMemory of [undefined, NaN, 0, -1, Infinity, '4'])
        assert.equal(getDeviceMemoryMiB({ deviceMemory }), 0);
    assert.equal(getDeviceMemoryMiB({ deviceMemory: 0.5 }), 512);
    assert.equal(getDeviceMemoryMiB({ deviceMemory: 8 }), 8192);
});
