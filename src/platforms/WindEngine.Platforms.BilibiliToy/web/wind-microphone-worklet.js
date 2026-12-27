class WindMicrophone extends AudioWorkletProcessor {
    constructor() { super(); this.block = new Int16Array(1024); this.count = 0; }
    process(inputs) {
        const channel = inputs[0]?.[0];
        if (channel) for (const value of channel) {
            this.block[this.count++] = Math.round(Math.max(-1, Math.min(1, value)) * (value < 0 ? 32768 : 32767));
            if (this.count === this.block.length) {
                this.port.postMessage(this.block, [this.block.buffer]);
                this.block = new Int16Array(1024);
                this.count = 0;
            }
        }
        return true;
    }
}
registerProcessor('wind-microphone', WindMicrophone);
