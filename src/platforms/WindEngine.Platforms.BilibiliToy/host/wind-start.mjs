import { toyRuntime } from './wind-runtime-info.mjs';
import { loadToyWasm } from './wind-wasm.mjs';

export async function startBilibiliToy({ canvas, backend, configure, onDownload, onStage } = {}) {
    canvas ??= document.querySelector('canvas');
    if (!canvas) throw new Error('WindEngine requires a canvas.');
    // Do not fetch the payload on import. A game can check access before calling startBilibiliToy.
    const [wasm, bindings, { createBrowserHost, fetchAsset }, { toyClient }, { createToyBridge }, { connectGravity }] =
        await Promise.all([
            loadToyWasm(toyRuntime, onDownload),
            import('../runtime/index.mjs'),
            import('./wind-browser.mjs').then(({ createBrowserHost, prepareToyAssets }) =>
                ({ createBrowserHost, fetchAsset: prepareToyAssets() })),
            import('./wind-toy.mjs'),
            import('./wind-toy-bridge.mjs'), import('./wind-gravity.mjs')
        ]);
    onStage?.('runtime');
    const runtime = await bindings.default.boot(wasm ? { wasm } : new URL('../runtime/wasm', import.meta.url).href);
    const memory = () => runtime.localHeapViewU8?.() || runtime.Module.HEAPU8;
    const game = bindings.BilibiliToyApplication;
    backend ??= new URL(location.href).searchParams.get('backend') ?? game.getGraphicsBackend();
    onStage?.('graphics');
    const host = await createBrowserHost({
        canvas, backend, fetchAsset, onStage, settingsKey: game.getSettingsKey(), fileSystem: runtime.Module.FS, memory,
        updateSurfaceMetrics: game.updateSurfaceMetrics,
        hitTestFocusedTextInput: game.hitTestFocusedTextInput,
        updateTextInputOcclusion: game.updateTextInputOcclusion,
    });
    let cleanup;
    let disconnectGravity, unsubscribeClose, closed = false;
    function dispose() {
        if (closed) return;
        closed = true;
        unsubscribeClose?.();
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
        const toyBridge = createToyBridge(toyClient);
        game.getToyBridge = () => toyBridge;
        game.getBridge = () => host.bridge;
        game.getSystemLanguage = host.getSystemLanguage;
        game.getDeviceMemoryMiB = host.getDeviceMemoryMiB;
        game.allocateMultisampleTexture = host.allocateMultisampleTexture;
        onStage?.('scene');
        cleanup = configure?.({ bindings, host, memory, toy: toyClient });
        const session = game.create(host.backend, host.size.width, host.size.height);
        host.attach(session, 60, () => game.usesPresentationPolicy(session));
        if (game.isGravityEnabled()) disconnectGravity = connectGravity(host.canvas, session);
        window.addEventListener('pagehide', dispose, { once: true });
        unsubscribeClose = toyClient.onPageClose(dispose);
        return dispose;
    } catch (error) {
        dispose();
        throw error;
    }
}
