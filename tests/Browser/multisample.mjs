import { createBrowserSurface } from '../../src/platforms/WindEngine.Platforms.Web/web/wind-surface.mjs';
import { createWebGPU } from '../../src/platforms/WindEngine.Platforms.Web/web/wind-webgpu.mjs';

export async function probeMultisample(backend) {
    const gpu = backend === 'webgpu', legacy = backend === 'webgl1';
    const heap = new Uint8Array(32768), floats = new Float32Array(heap.buffer), ints = new Int32Array(heap.buffer);
    const canvas = document.createElement('canvas');
    if (legacy) {
        const getContext = canvas.getContext.bind(canvas);
        canvas.getContext = (type, ...args) => type === 'webgl2' ? null : getContext(type, ...args);
    }
    document.body.appendChild(canvas);
    const api = gpu ? createWebGPU(() => heap) : createBrowserSurface(() => heap);
    const clear = gpu ? api.clear : api.clearWebGL;
    const check = (condition, message) => { if (!condition) throw new Error(message); };
    const commandOffset = 256, readOffset = 4096;
    function draw(points, id, width, height, source = 0) {
        for (const [i, point] of points.entries()) {
            floats.set(point, i * 5);
            heap.fill(255, i * 20 + 16, i * 20 + 20);
        }
        heap.fill(0, commandOffset, commandOffset + 472);
        ints.set([0, 0, id, width, height, source, 0, points.length], commandOffset / 4);
        api.submitDrawsFromWasm(0, points.length, commandOffset, 1);
    }
    async function read(id, width, height) {
        const bytes = width * height * 4;
        const ok = gpu ? await api.readTextureAsync(id, width, height, readOffset, bytes)
            : api.readTextureFromWasm(id, width, height, readOffset, bytes);
        check(ok, 'Scene readback failed.');
        return heap.slice(readOffset, readOffset + bytes);
    }
    const partial = bytes => bytes.filter((value, i) => i % 4 === 0 && value > 0 && value < 255).length;

    try {
        if (gpu) await api.initialize(canvas);
        else api.initialize(canvas, document.body, { invokeMethodAsync: async () => {} });
        const maxSize = api.getMaxTextureSize();
        check(Number.isInteger(maxSize) && maxSize >= 41, 'Invalid 2D texture limit.');
        if (legacy) {
            check(!api.allocateMultisampleTexture(2, 41, 27), 'WebGL 1 should fall back to 1×.');
            return { samples: 1 };
        }

        const results = [];
        for (const [width, height] of [[41, 27], [23, 19]]) {
            check(api.allocateTexture(1, width, height) && api.allocateTexture(3, width, height), '1× allocation failed.');
            check(api.allocateMultisampleTexture(2, width, height), '4× allocation failed.');
            const triangle = [[1, 1, 0, 0], [width - 2, 3, 0, 0], [3, height - 2, 0, 0]];
            for (const id of [1, 2]) {
                clear(id, width, height, 0, 0, width, height, 0, 0, 0, 1);
                draw(triangle, id, width, height);
            }
            const single = await read(1, width, height), resolved = await read(2, width, height);
            check(partial(single) === 0 && partial(resolved) >= height, 'Incorrect edge coverage.');

            clear(2, width, height, 0, 0, width, height, 0, 0, 0, 1);
            draw(triangle.map(([x, y, u, v]) => [width - 1 - x, y, u, v]), 2, width, height);
            const quad = [[0, 0, 0, 0], [0, height, 0, 1], [width, height, 1, 1],
                [0, 0, 0, 0], [width, height, 1, 1], [width, 0, 1, 0]];
            draw(gpu ? quad : quad.map(([x, y, u, v]) => [x, y, u, 1 - v]), 3, width, height, 2);
            const sampled = await read(3, width, height);
            check(sampled.some((value, i) => value !== resolved[i]), 'Sampling returned the earlier resolve.');
            const updated = await read(2, width, height);
            check(sampled.every((value, i) => value === updated[i]), 'Resolved sampling differs from direct readback.');

            const renderer = api.meshRenderer();
            for (const [i, vertex] of [[-.8, -.65], [.8, -.65], [0, .85]].entries()) {
                floats.set([...vertex, 0, 0, 0, 1, 0, 0, 1, 1, 1, 1], i * 12);
            }
            ints.set([0, 1, 2], 192 / 4);
            const mesh = renderer.createMesh(0, 3, 192, 3);
            clear(2, width, height, 0, 0, width, height, 0, 0, 0, 1);
            renderer.clearMeshDepth(2, width, height, 1);
            for (const [z, r, g] of [[.2, 1, 0], [.7, 0, 1]]) {
                floats.set([1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, z, 1,
                    r, g, 0, 1, 0, 0, 1, 1, 0, 0, 0, 0], commandOffset / 4);
                renderer.drawMesh(mesh, 2, width, height, 0, commandOffset);
            }
            const depth = await read(2, width, height);
            const center = 4 * (Math.floor(height / 2) * width + Math.floor(width / 2));
            check(depth[center] === 255 && depth[center + 1] === 0, 'Near triangle failed to occlude the far triangle.');
            renderer.deleteMesh(mesh);
            for (const id of [1, 2, 3]) api.deleteTexture(id);
            results.push({ width, height, samples: 4, partial: partial(resolved) });
        }
        return results;
    } finally {
        api.dispose();
        canvas.remove();
    }
}
