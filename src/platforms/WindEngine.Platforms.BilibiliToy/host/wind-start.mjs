import * as bindings from '../runtime/index.mjs';
import { createBrowserHost } from './wind-browser.mjs';
import { connectGravity } from './wind-gravity.mjs';

export async function startBrowserGame({ canvas, backend, configure } = {}) {
    canvas ??= document.querySelector('canvas');
    if (!canvas) throw new Error('WindEngine requires a canvas.');
    const runtime = await bindings.default.boot(new URL('../runtime/wasm', import.meta.url).href);
    const memory = () => runtime.localHeapViewU8?.() || runtime.Module.HEAPU8;
    const game = bindings.BrowserApplication;
    backend ??= new URL(location.href).searchParams.get('backend') ?? game.getGraphicsBackend();
    const host = await createBrowserHost({
        canvas, backend, settingsKey: game.getSettingsKey(), fileSystem: runtime.Module.FS, memory,
        updateSurfaceMetrics: game.updateSurfaceMetrics,
        hitTestFocusedTextInput: game.hitTestFocusedTextInput,
        updateTextInputOcclusion: game.updateTextInputOcclusion,
    });
    let cleanup;
    let disconnectGravity;
    function dispose() {
        window.removeEventListener('pagehide', dispose);
        try {
            disconnectGravity?.();
            cleanup?.();
        } finally {
            cleanup = undefined;
            host.dispose();
        }
    }
    try {
        game.getBridge = () => host.bridge;
        game.getSystemLanguage = host.getSystemLanguage;
        game.getDeviceMemoryMiB = host.getDeviceMemoryMiB;
        game.allocateMultisampleTexture = host.allocateMultisampleTexture;
        cleanup = configure?.({ bindings, host, memory });
        const session = game.create(host.backend, host.size.width, host.size.height);
        host.attach(session, 60, () => game.usesPresentationPolicy(session));
        if (game.isGravityEnabled()) disconnectGravity = connectGravity(host.canvas, session);
        window.addEventListener('pagehide', dispose, { once: true });
        return dispose;
    } catch (error) {
        dispose();
        throw error;
    }
}
