import { bindGalleryVideoBundle } from "./video-bundle.mjs";

const startup = document.querySelector('#startup');
const readDemoId = () => location.hash.slice(1);
const address = new URL(location.href);
const requestedBackend = address.searchParams.get('backend');
const backend = requestedBackend === 'webgl' || (requestedBackend !== 'webgpu' && !navigator.gpu)
    ? 'webgl'
    : 'webgpu';

// Opt-in and local only. No events are retained on an ordinary gallery visit.
const imeTrace = address.searchParams.get('imeTrace') === '1' ? createImeTrace() : null;

try {
    const { startBrowserGame } = await import('./wind/wind-start.mjs');
    await startBrowserGame({
        backend,
        configure({ bindings, host }) {
            imeTrace?.attach(host);
            const gallery = bindings.GalleryBrowser;
            const disposeVideoBundle = bindGalleryVideoBundle(host, gallery);
            gallery.readDemoId = readDemoId;
            gallery.writeDemoId = (id) => {
                if (readDemoId() !== id) history.pushState(null, '', `#${id}`);
            };
            const onAddressChanged = () => gallery.addressChanged(readDemoId());
            window.addEventListener('hashchange', onAddressChanged);
            return () => {
                window.removeEventListener('hashchange', onAddressChanged);
                imeTrace?.dispose();
                disposeVideoBundle();
            };
        },
    });
    startup.hidden = true;
} catch (error) {
    startup.textContent = `无法启动 WebAssembly：${error.message ?? error}`;
    if (backend === 'webgpu') {
        address.searchParams.set('backend', 'webgl');
        const fallback = document.createElement('a');
        fallback.href = address.href;
        fallback.textContent = '用 WebGL 打开';
        startup.append('　', fallback);
    }
    console.error(error);
}

function createImeTrace() {
    const controller = new AbortController();
    const events = [];
    const limit = 160;
    let recording = true;
    // Only the characters needed for the test word and whitespace are shown.
    function redact(text) {
        if (typeof text !== 'string') return null;
        if (text.length <= 24 && /^(?:s(?:h(?:e)?)?|[ \t\n\r])*$/.test(text)) return text;
        return `[${text.length} chars]`;
    }
    function record(...fields) {
        if (!recording || readDemoId() !== 'editing') return;
        if (events.length >= limit) events.shift();
        events.push([Math.round(performance.now()), ...fields]);
    }
    const snapshot = (node) => node instanceof HTMLTextAreaElement
        ? ['textarea', redact(node.value), node.selectionStart, node.selectionEnd]
        : ['contentEditable', redact(node.textContent), getSelection()?.anchorOffset, getSelection()?.focusOffset];
    const specialKeys = new Set(['Enter', 'Backspace', 'Delete', 'Tab', 'Escape', ' ', 'Unidentified', 'Process']);
    for (const type of ['compositionstart', 'compositionupdate', 'compositionend', 'beforeinput', 'input', 'keydown', 'keyup', 'selectionchange', 'focusin', 'focusout']) {
        document.addEventListener(type, (event) => {
            const node = event.target === document ? document.activeElement : event.target;
            if (node?.getAttribute('aria-label') !== 'Game text input' && !node?.matches?.('main [contenteditable=true]')) return;
            if (type === 'keydown' || type === 'keyup') {
                record(type, specialKeys.has(event.key) ? event.key : 'other', event.keyCode === 229 ? 229 : null,
                    event.isComposing, ...snapshot(node));
            } else {
                record(type, event.inputType ?? null, redact(event.data), event.isComposing ?? null, ...snapshot(node));
            }
        }, { capture: true, signal: controller.signal });
    }

    const panel = document.createElement('div');
    panel.style.cssText = 'position:fixed;z-index:1000;top:max(8px,env(safe-area-inset-top));right:max(8px,env(safe-area-inset-right));background:#101722;padding:6px;border-radius:4px';
    const copy = document.createElement('button');
    copy.textContent = '复制 IME 诊断';
    const fallback = document.createElement('textarea');
    fallback.rows = 6;
    fallback.readOnly = true;
    fallback.hidden = true;
    fallback.setAttribute('aria-label', 'IME 诊断，长按复制');
    fallback.style.cssText = 'display:none;width:min(72vw,32rem);margin-top:8px';
    // Do not let a mouse/touch click move focus and finish composition before copying.
    copy.addEventListener('pointerdown', event => event.preventDefault());
    copy.addEventListener('click', async () => {
        recording = false;
        const report = JSON.stringify({ version: 'ime-trace-1', events });
        try {
            await navigator.clipboard.writeText(report);
            copy.textContent = '已复制，请粘贴到聊天';
        } catch {
            fallback.hidden = false;
            fallback.style.display = 'block';
            fallback.value = report;
            copy.textContent = '请长按日志并复制';
        }
    });
    panel.append(copy, fallback);
    document.body.append(panel);

    return {
        attach(host) {
            const setTextInputEnabled = host.bridge.setTextInputEnabled;
            let previousState;
            host.bridge.setTextInputEnabled = function (enabled, text, anchor, caret, ...args) {
                if (!previousState || enabled !== previousState[0] || text !== previousState[1] ||
                    anchor !== previousState[2] || caret !== previousState[3]) {
                    previousState = [enabled, text, anchor, caret];
                    record('setTextInputEnabled', enabled, redact(text), anchor, caret);
                }
                return setTextInputEnabled.call(this, enabled, text, anchor, caret, ...args);
            };
            const attach = host.attach;
            host.attach = function (session, ...args) {
                for (const [name, textArg] of [
                    ['dispatchTextEdit', 2], ['dispatchTextInput', 0], ['dispatchTextSelection', -1],
                    ['dispatchTextComposition', 0], ['dispatchTextCompositionRange', 0],
                ]) {
                    if (typeof session[name] !== 'function') continue;
                    const invoke = session[name];
                    session[name] = function (...values) {
                        const inputs = values.map((value, index) => index === textArg ? redact(value) : value);
                        const result = invoke.apply(this, values);
                        record(name, ...inputs, result?.text !== undefined
                            ? [redact(result.text), result.selectionAnchor, result.selectionCaret]
                            : null);
                        return result;
                    };
                }
                return attach.call(this, session, ...args);
            };
        },
        dispose() {
            controller.abort();
            panel.remove();
        },
    };
}
