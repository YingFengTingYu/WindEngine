import test from 'node:test';
import assert from 'node:assert/strict';
import { createGamepadPoller } from '../../src/platforms/WindEngine.Platforms.Web/web/wind-gamepad.mjs';

test('four physical controllers retain distinct identities across a disconnect and slot reuse', () => {
    const pad = index => ({ index, id: 'Xbox', mapping: 'standard', connected: true, axes: [index / 4, 0], buttons: [{ pressed: true }] });
    const devices = Array.from({ length: 4 }, (_, i) => pad(i));
    const poller = createGamepadPoller({ getGamepads: () => devices });
    const frame = poller.readFour();
    const ids = frame.map(s => s[0]);
    assert.equal(new Set(ids).size, 4);
    assert.ok(frame.every(s => s[1] === 0x1000));
    poller.disconnect(devices[1]);
    devices[1] = null;
    assert.equal(poller.readFour(), frame);
    assert.deepEqual(frame.map(s => s[0]), [ids[0], ids[2], ids[3], -1]);
    devices[1] = pad(1);
    poller.readFour();
    assert.ok(!ids.includes(frame[1][0]));
    poller.disconnect(devices[0]);
    devices[0] = null;
    assert.ok(poller.readFour()[0][0] > 0);
});
