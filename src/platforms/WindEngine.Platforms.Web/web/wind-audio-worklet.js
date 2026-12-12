class WindPcmOutputProcessor extends AudioWorkletProcessor {
    constructor(options) {
        super();
        this.channels = Math.max(1, options.processorOptions?.channels || 2);
        this.maxQueueFrames = Math.max(128, options.processorOptions?.maxQueueFrames || 44100);
        this.queue = [];
        this.queuedFrames = 0;
        this.consumedFrames = 0;
        this.processCount = 0;
        this.port.onmessage = (event) => this.handleMessage(event.data);
    }

    handleMessage(message) {
        if (message?.type === 'flush') {
            this.queue = [];
            this.queuedFrames = 0;
            this.consumedFrames = 0;
            return;
        }

        if (message?.type !== 'queue' || !(message.samples instanceof ArrayBuffer)) {
            return;
        }

        const samples = new Int16Array(message.samples, 0, Math.floor(message.samples.byteLength / 2));
        const frameCount = Math.min(
            Math.max(0, Math.trunc(message.frameCount ?? samples.length / this.channels)),
            Math.floor(samples.length / this.channels),
        );
        if (frameCount <= 0) {
            return;
        }

        this.queue.push({ samples: samples.subarray(0, frameCount * this.channels), offset: 0 });
        this.queuedFrames += frameCount;
        this.dropFrames(this.queuedFrames - this.maxQueueFrames);
    }

    dropFrames(frameCount) {
        let remaining = frameCount;
        while (remaining > 0 && this.queue.length > 0) {
            const item = this.queue[0];
            const itemFrames = Math.floor((item.samples.length - item.offset) / this.channels);
            const dropped = Math.min(remaining, itemFrames);
            item.offset += dropped * this.channels;
            this.queuedFrames = Math.max(0, this.queuedFrames - dropped);
            this.consumedFrames += dropped;
            remaining -= dropped;
            if (item.offset >= item.samples.length) {
                this.queue.shift();
            }
        }
    }

    process(inputs, outputs) {
        const output = outputs[0];
        const frameCount = output[0]?.length || 0;
        for (let frame = 0; frame < frameCount; frame++) {
            if (this.queue.length === 0) {
                for (let channel = 0; channel < output.length; channel++) {
                    output[channel][frame] = 0;
                }
                continue;
            }

            const item = this.queue[0];
            for (let channel = 0; channel < output.length; channel++) {
                const sourceChannel = Math.min(channel, this.channels - 1);
                output[channel][frame] = item.samples[item.offset + sourceChannel] / 32768;
            }

            item.offset += this.channels;
            this.queuedFrames = Math.max(0, this.queuedFrames - 1);
            this.consumedFrames++;
            if (item.offset >= item.samples.length) {
                this.queue.shift();
            }
        }

        this.processCount++;
        if ((this.processCount & 7) === 0 || this.queuedFrames === 0) {
            this.reportConsumedFrames();
        }

        return true;
    }

    reportConsumedFrames() {
        if (this.consumedFrames <= 0) {
            return;
        }

        this.port.postMessage({
            type: 'consumed',
            frameCount: this.consumedFrames,
        });
        this.consumedFrames = 0;
    }
}

registerProcessor('wind-pcm-output', WindPcmOutputProcessor);
