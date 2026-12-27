// Only failures reported by the browser's device/context acquisition APIs are retryable.
export class GraphicsUnavailable extends Error {}

export function browserBackend(value = 'auto') {
    const name = value.toLowerCase();
    if (name === 'auto' || name === 'webgpu' || name === 'webgl') return name;
    throw new RangeError(`Unsupported browser graphics backend ${value}.`);
}

export async function initializeBrowserGraphics(canvas, requested, saved, createGpu, initializeSurface) {
    // Prefer native ASTC on WebGL in mobile WebViews. BrowserRegistry uses the TextRegistry "s:" tag.
    const order = requested !== 'auto' ? [requested]
        : saved?.toLowerCase() === 's:webgpu' ? ['webgpu', 'webgl'] : ['webgl', 'webgpu'];
    const failures = [];
    for (const backend of order) {
        const gpu = backend === 'webgpu' ? createGpu() : null;
        try {
            if (gpu) await gpu.initialize(canvas);
            const size = initializeSurface(canvas, gpu !== null);
            return { canvas, gpu, backend, size };
        } catch (error) {
            const bound = gpu?.hasCanvasContext;
            try {
                gpu?.dispose();
            } catch (cleanup) {
                throw new AggregateError([error, cleanup], 'WebGPU initialization and cleanup failed.');
            }
            if (requested !== 'auto' || !(error instanceof GraphicsUnavailable)) throw error;
            failures.push(error);
            // unconfigure() releases the presentation resources, but cannot change the canvas context type.
            if (bound && failures.length < order.length) {
                const replacement = canvas.cloneNode(true);
                canvas.replaceWith(replacement);
                canvas = replacement;
            }
        }
    }
    throw new AggregateError(failures, 'No browser graphics backend could create a device.');
}
