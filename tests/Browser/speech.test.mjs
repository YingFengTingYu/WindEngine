import test from "node:test";
import assert from "node:assert/strict";
import { createSpeechController } from "../../src/platforms/WindEngine.Platforms.Web/web/wind-speech.mjs";

function fixture() {
    const calls = [];
    const synthesis = {
        getVoices: () => [
            { voiceURI: "local-voice", name: "Microsoft Huihui Desktop - Chinese", lang: "zh-CN", localService: true },
            { voiceURI: "remote-voice", name: "Cloud", lang: "en", localService: false }
        ],
        speak: utterance => calls.push(utterance),
        cancel() { }, resume() { }, addEventListener() { }
    };
    class Utterance { constructor(text) { this.text = text; } }
    return { calls, synthesis, controller: createSpeechController({ synthesis, Utterance }) };
}

test("unsupported hosts are unavailable and only local voices are listed", () => {
    assert.equal(createSpeechController().isSupported(), false);
    const { controller } = fixture();
    assert.deepEqual(JSON.parse(controller.getVoicesJson()), [{ id: "local-voice", name: "Microsoft Huihui", language: "zh-CN" }]);
});

test("interrupt and stop invalidate old callbacks and queued text", () => {
    const { controller, calls } = fixture();
    controller.speak("old", "zh-CN", "", 80, 0, false);
    controller.speak("queued", "zh-CN", "", 80, 0, false);
    controller.speak("new", "zh-CN", "", 80, 0, true);
    calls[0].onend();
    assert.deepEqual(calls.map(item => item.text), ["old", "new"]);
    controller.stop();
    calls[1].onend();
    controller.resume();
    assert.equal(calls.length, 2);
});

test("pending text is bounded and settings apply without interpreting markup", () => {
    const { controller, calls } = fixture();
    controller.speak("<voice>literal</voice>", "zh-CN", "missing", 60, 10, false);
    assert.equal(calls[0].text, "<voice>literal</voice>");
    assert.equal(calls[0].volume, 0.6);
    assert.equal(calls[0].rate, 2);
    assert.equal(calls[0].voice.voiceURI, "local-voice");
    for (let index = 0; index < 100; index++) controller.speak(String(index), "zh-CN", "", 80, 0, false);
    calls[0].onend();
    assert.equal(calls[1].text, "84");
});

test("browser activation denial waits for a user gesture", () => {
    const { controller, calls } = fixture();
    controller.speak("resume me", "zh-CN", "", 80, 0, false);
    calls[0].onerror({ error: "not-allowed" });
    assert.equal(controller.getState(), 1);
    assert.equal(calls.length, 1);
    controller.resume();
    assert.equal(calls[1].text, "resume me");
    assert.equal(controller.getState(), 2);
});

test("a failed native service reports unavailable", () => {
    const { controller, calls } = fixture();
    controller.speak("test", "zh-CN", "", 80, 0, false);
    calls[0].onerror({ error: "synthesis-unavailable" });
    assert.equal(controller.isSupported(), false);
});
