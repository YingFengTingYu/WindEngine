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

test('scheduled PCM follows device time and cancels each timeline independently', t => {
    const { window, surface } = createInputSurface(t, { async invokeMethodAsync() {} });
    const sources = [];
    let clock = 12;
    window.AudioContext = class {
        state = 'running';
        get currentTime() { return clock; }
        createScriptProcessor() { return { connect() {}, disconnect() {} }; }
        createGain() { return { connect() {}, disconnect() {}, gain: {} }; }
        createBuffer(channels, frames) {
            const data = Array.from({ length: channels }, () => new Float32Array(frames));
            return { getChannelData: channel => data[channel] };
        }
        createBufferSource() {
            const source = {
                connect(gain) { this.gain = gain.gain; },
                start(time, offset) { this.time = time; this.offset = offset; },
                stop() { this.stopped = true; }
            };
            sources.push(source);
            return source;
        }
        async close() {}
    };
    const audio = surface.audio;
    const samples = new Uint8Array(Float32Array.of(.5, -.25, .125, 0).buffer);
    assert.equal(audio.queuePcm(samples, 1), 1);
    for (const id of [1, 2]) {
        assert.equal(audio.getOutputTime(id, .5), 0);
        audio.schedulePcm(id, .25, samples, 2);
        assert.equal(audio.getOutputTime(id, 1), 0);
    }
    clock += .125;
    assert.equal(audio.getOutputTime(1, .75), .125);
    assert.equal(sources[0].gain.value, .75);
    assert.equal(sources[1].time, 12.25);
    assert.deepEqual(Array.from(sources[0].buffer.getChannelData(0)), [.5, .125]);
    audio.stopOutput(1);
    assert.ok(sources[0].stopped && !sources[1].stopped);
    assert.equal(audio.getOutputTime(1, 1), 0);
    assert.equal(audio.getOutputTime(2, 1), .125);
    assert.equal(audio.getQueuedFrames(), 1);
    audio.schedulePcm(2, 0, samples, 2);
    assert.equal(sources.length, 2, 'discard a late block');
    audio.flush();
    assert.ok(sources[1].stopped);
});
