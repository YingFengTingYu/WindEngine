import { createBrowserSurface } from '../../src/platforms/WindEngine.Platforms.Web/web/wind-surface.mjs';

export function createInputSurface(t, host, windowOptions = {}) {
    const rect = { left: 0, top: 0, right: 800, bottom: 600, width: 800, height: 600 };
    const element = () => Object.assign(new EventTarget(), {
        style: {},
        getBoundingClientRect: () => rect,
        appendChild() {},
        insertAdjacentElement() {},
        attributes: new Map(),
        setAttribute(key, value) { this.attributes.set(key, value); },
        removeAttribute(key) { this.attributes.delete(key); },
        setSelectionRange(start, end, direction) {
            Object.assign(this, { selectionStart: start, selectionEnd: end, selectionDirection: direction });
        },
        focus() {},
        remove() {},
    });
    const document = Object.assign(new EventTarget(), { createElement: element, documentElement: element() });
    const window = Object.assign(new EventTarget(), {
        setTimeout, setInterval: () => 0, clearInterval,
        requestAnimationFrame: () => 0,
        getComputedStyle: () => ({ paddingLeft: '0', paddingRight: '0', paddingTop: '0', paddingBottom: '0' }),
        ...windowOptions,
    });
    for (const [key, value] of Object.entries({ window, document })) {
        Object.defineProperty(globalThis, key, { configurable: true, value });
    }
    let input, ime, password;
    const surface = createBrowserSurface(() => {});
    const stage = element();
    stage.appendChild = value => { ime ??= value; };
    stage.insertAdjacentElement = (_, value) => {
        if (value.type === 'password') password = value;
        else input = value;
    };
    t.after(() => {
        surface.dispose();
        delete globalThis.window;
        delete globalThis.document;
    });
    const canvas = element();
    surface.initialize(canvas, stage, host, true);
    return { surface, input, ime, password, window, canvas };
}
