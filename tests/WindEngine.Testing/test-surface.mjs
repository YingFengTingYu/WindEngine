import { createBrowserSurface } from './wind-surface.mjs';

export function initializeGraphics(runtime) {
    const surface = createBrowserSurface(() => runtime.localHeapViewU8?.() || runtime.Module.HEAPU8);
    const canvas = document.createElement('canvas');
    canvas.hidden = true;
    document.body.appendChild(canvas);
    surface.initialize(canvas, document.body, null);
    globalThis.windTest = surface;
}

// NativeAOT-LLVM players access installed assets via the Emscripten filesystem.
export async function mountEngineAssets(runtime) {
    const { readCatalog } = await import('./wind/wind-assets.mjs');
    const fs = runtime.Module.FS;
    fs.mkdirTree('/wind-assets');
    async function mount(name) {
        const response = await fetch(new URL('./wind/wind-assets/' + name, import.meta.url));
        if (!response.ok) throw Error(name + ': HTTP ' + response.status);
        const bytes = new Uint8Array(await response.arrayBuffer());
        const path = '/wind-assets/' + name;
        fs.writeFile(path, bytes);
        if (!bytes.length || fs.stat(path).size !== bytes.length) throw Error('Incomplete asset ' + name);
        return bytes;
    }
    const catalog = readCatalog(await mount('engine.catalog'));
    await Promise.all(catalog.bundles.map(bundle => mount(bundle.hash + '.bundle')));
}
