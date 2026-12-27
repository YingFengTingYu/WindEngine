import { toyClient } from './wind-toy.mjs';

export function createMicrophone(memory, client = toyClient) {
    function stop(source) {
        client.stopMedia(source).catch(() => source.getTracks().forEach(track => track.stop()));
    }
    let generation = 0, stream, context, node, ring, head = 0, count = 0;
    function close() {
        generation++;
        if (node) { node.port.onmessage = null; node.disconnect(); }
        if (stream) stop(stream);
        if (context && context.state !== 'closed') void context.close().catch(() => {});
        stream = context = node = ring = null;
        head = count = 0;
    }
    async function open() {
        close();
        const version = generation;
        try {
            const obtained = await client.requestMicrophone();
            if (generation !== version) { stop(obtained); return 0; }
            stream = obtained;
            const audio = context = new AudioContext();
            await audio.audioWorklet.addModule(new URL('./wind-microphone-worklet.js', import.meta.url));
            if (generation !== version) return 0;
            ring = new Int16Array(audio.sampleRate);
            node = new AudioWorkletNode(audio, 'wind-microphone', { channelCount: 1, channelCountMode: 'explicit' });
            node.port.onmessage = ({data}) => {
                if (generation !== version) return;
                for (const sample of data) {
                    ring[(head + count) % ring.length] = sample;
                    if (count === ring.length) head = (head + 1) % ring.length;
                    else count++;
                }
            };
            audio.createMediaStreamSource(stream).connect(node);
            node.connect(audio.destination); // The processor emits silence.
            await audio.resume();
            return generation === version ? audio.sampleRate : 0;
        } catch (error) {
            if (generation === version) close();
            return error?.name === 'NotAllowedError' || ['user_denied', 'permission_denied'].includes(error?.type) ? -1 : 0;
        }
    }
    function read(pointer, length) {
        if (!stream?.active || !ring) return -1;
        const n = Math.min(count, length);
        const output = new Int16Array(memory().buffer, pointer >>> 0, n);
        const first = Math.min(n, ring.length - head);
        output.set(ring.subarray(head, head + first));
        output.set(ring.subarray(0, n - first), first);
        head = (head + n) % ring.length;
        count -= n;
        return n;
    }
    return { open, read, close };
}
