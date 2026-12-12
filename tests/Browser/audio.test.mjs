import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import vm from 'node:vm';
import { createInputSurface } from './input-surface.mjs';

test('worklet handles short blocks, underrun, overflow and flush', () => {
    let Processor;
    const replies = [];
    const code = readFileSync(new URL('../../src/platforms/WindEngine.Platforms.Web/web/wind-audio-worklet.js', import.meta.url), 'utf8');
    vm.runInNewContext(code, {
        ArrayBuffer, Int16Array,
        AudioWorkletProcessor: class { port = { postMessage: message => replies.push(message) }; },
        registerProcessor(name, type) {
            assert.equal(name, 'wind-pcm-output');
            Processor = type;
        },
    });
    const worklet = new Processor({ processorOptions: { channels: 2, maxQueueFrames: 128 } });
    const queue = (values, frameCount) => worklet.port.onmessage({
        data: { type: 'queue', samples: Int16Array.from(values).buffer, frameCount },
    });
    function pull(count) {
        const output = [new Float32Array(count).fill(1), new Float32Array(count).fill(1)];
        assert.equal(worklet.process([], [output]), true);
        return output.map(channel => Array.from(channel));
    }
    queue([15, 16], 0);
    queue([16384, -16384, 100, 200], 1);
    queue([8192, -8192], 1);
    assert.deepEqual(pull(1), [[.5], [-.5]]);
    assert.deepEqual(pull(3), [[.25, 0, 0], [-.25, 0, 0]]);
    assert.equal(replies[0].frameCount, 2);
    queue(Array.from({ length: 260 }, (_, i) => i), 130);
    assert.equal(worklet.queuedFrames, 128);
    assert.deepEqual(pull(1), [[4 / 32768], [5 / 32768]]);
    worklet.port.onmessage({ data: { type: 'flush' } });
    assert.deepEqual(pull(1), [[0], [0]]);
});

test('fallback PCM output respects frame count and does not replay old samples', t => {
    const { window, surface } = createInputSurface(t, { async invokeMethodAsync() {} });
    const processor = { connect() {}, disconnect() {} };
    window.AudioContext = class {
        state = 'running';
        createScriptProcessor() { return processor; }
        async close() {}
    };
    const audio = surface.audio;
    const bytes = Uint8Array.from([0, 64, 0, 192, 0, 32, 0, 32]);
    assert.equal(audio.queuePcm(bytes, 0), 0);
    assert.equal(audio.queuePcm(bytes, 1), 1);
    const channels = [new Float32Array(3), new Float32Array(3)];
    const render = () => processor.onaudioprocess({ outputBuffer: { getChannelData: i => channels[i] } });
    render();
    assert.deepEqual(Array.from(channels[0]), [.5, 0, 0]);
    assert.deepEqual(Array.from(channels[1]), [-.5, 0, 0]);
    assert.equal(audio.getQueuedFrames(), 0);
    assert.equal(audio.queuePcm(bytes, 7), 2);
    audio.flush();
    render();
    assert.ok(channels.every(channel => channel.every(value => value === 0)));
});
