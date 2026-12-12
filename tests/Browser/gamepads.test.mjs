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

test('rumble follows each physical pad and preserves the other player on disconnect', () => {
    const writes = [];
    const pads = [0, 1].map(index => ({
        index, id: 'Xbox', mapping: 'standard', connected: true, axes: [0, 0, 0, 0],
        buttons: Array.from({ length: 16 }, (_, i) => ({ pressed: i === 10 || i === 11 })),
        vibrationActuator: {
            playEffect: (_, { strongMagnitude, weakMagnitude }) => writes.push([index, strongMagnitude, weakMagnitude]),
            reset: () => writes.push([index, 0, 0]),
        },
    }));
    const poller = createGamepadPoller({ getGamepads: () => pads });
    const [first, other] = poller.readFour();
    assert.equal(first[1], 0xc0);
    assert.equal(poller.capabilities(other[0]), 0x2ff3ff);
    poller.vibrate(first[0], 1000, 0.2, 0.8);
    poller.vibrate(other[0], 1000, 0.7, 0.3);
    poller.disconnect(pads[0]);
    pads[0] = null;
    poller.readFour();
    assert.deepEqual(writes, [[0, 0.2, 0.8], [1, 0.7, 0.3], [0, 0, 0]]);
    poller.reset();
    assert.deepEqual(writes.at(-1), [1, 0, 0]);
});

test('blur stops motors and invalidates earlier handles even when the same index returns', () => {
    let focused = true;
    const effects = [];
    const pad = { index: 0, id: 'Xbox', mapping: 'standard', connected: true, axes: [NaN, Infinity], buttons: [],
        vibrationActuator: { playEffect: () => effects.push('on'), reset: () => effects.push('off') } };
    const poller = createGamepadPoller({ getGamepads: () => [pad] }, () => focused);
    const [first] = poller.readFour();
    const id = first[0];
    assert.ok(first[2] === 0 && first[3] === 0);
    assert.ok(poller.vibrate(id, 100));
    focused = false;
    assert.ok(poller.readFour().every(sample => sample[0] === -1));
    assert.deepEqual(effects, ['on', 'off']);
    focused = true;
    assert.notEqual(poller.readFour()[0][0], id);
    assert.equal(poller.capabilities(id), -1);
    assert.equal(poller.vibrate(id, 100), false);
});
