export function createSpeechController({ synthesis, Utterance } = {}) {
    const queue = [];
    let current = null;
    let generation = 0;
    let blocked = false;
    let failed = false;

    function voices() {
        if (!synthesis || typeof Utterance !== "function") return [];
        try { return synthesis.getVoices().filter(voice => voice.localService === true); }
        catch { return []; }
    }
    function isSupported() { return !failed && voices().length > 0; }
    function shortName(name) {
        return /^Microsoft /i.test(name) ? name.split(" - ")[0].replace(/ Desktop$/i, "") : name;
    }
    function getVoicesJson() {
        return JSON.stringify(voices().map(voice => ({ id: voice.voiceURI, name: shortName(voice.name), language: voice.lang })));
    }
    function stop() {
        generation++;
        queue.length = 0;
        current = null;
        try { synthesis?.cancel(); } catch { failed = true; }
    }
    function pump() {
        if (current || blocked || !isSupported() || queue.length === 0) return;
        const command = queue.shift();
        const epoch = generation;
        try {
            const utterance = new Utterance(command.text);
            const installed = voices();
            const language = String(command.language || "").toLowerCase().replaceAll("_", "-");
            utterance.voice = installed.find(voice => voice.voiceURI === command.voiceId)
                ?? installed.find(voice => voice.lang.toLowerCase().replaceAll("_", "-") === language)
                ?? installed.find(voice => voice.lang.toLowerCase().split(/[-_]/)[0] === language.split("-")[0])
                ?? installed.find(voice => voice.default) ?? installed[0];
            utterance.lang = utterance.voice?.lang || command.language;
            utterance.volume = Math.max(0, Math.min(100, command.volume)) / 100;
            utterance.rate = Math.pow(2, Math.max(-10, Math.min(10, command.rate)) / 10);
            current = utterance;
            utterance.onend = () => {
                if (epoch !== generation || current !== utterance) return;
                current = null;
                pump();
            };
            utterance.onerror = event => {
                if (epoch !== generation || current !== utterance) return;
                current = null;
                if (event.error === "not-allowed") {
                    blocked = true;
                    queue.unshift(command);
                    if (queue.length > 16) queue.pop();
                } else if (event.error !== "canceled" && event.error !== "interrupted") {
                    failed = true;
                    queue.length = 0;
                } else {
                    pump();
                }
            };
            synthesis.speak(utterance);
        } catch {
            failed = true;
            current = null;
            queue.length = 0;
        }
    }
    function speak(text, language, voiceId, volume, rate, interrupt) {
        if (!isSupported() || !text?.trim()) return;
        if (interrupt) stop();
        if (queue.length >= 16) queue.shift();
        queue.push({ text: text.slice(0, 2400), language, voiceId, volume, rate });
        pump();
    }
    function resume() {
        blocked = false;
        if (voices().length > 0) failed = false;
        try { if (synthesis?.paused) synthesis.resume(); } catch { failed = true; }
        pump();
    }
    function voicesChanged() { failed = false; pump(); }
    synthesis?.addEventListener?.("voiceschanged", voicesChanged);
    function dispose() {
        synthesis?.removeEventListener?.("voiceschanged", voicesChanged);
        if (current || queue.length) stop();
    }
    return { isSupported, getVoicesJson, speak, stop, resume, dispose, getState: () => !isSupported() ? 0 : blocked ? 1 : 2 };
}
