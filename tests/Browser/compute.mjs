import { createWebGPU } from '../../src/platforms/WindEngine.Platforms.Web/web/wind-webgpu.mjs';

export async function probeCompute() {
    const heap = new Uint8Array(4096);
    const signed = new Int32Array(heap.buffer), unsigned = new Uint32Array(heap.buffer);
    const floats = new Float32Array(heap.buffer);
    const canvas = document.createElement('canvas');
    document.body.appendChild(canvas);
    const api = createWebGPU(() => heap);
    try {
        await api.initialize(canvas);
        const response = await fetch(new URL('../RenderEffectBlend/Compute.windfx', import.meta.url));
        if (!response.ok) throw new Error('Cannot load Compute.windfx.');
        const data = await response.arrayBuffer(), header = new DataView(data), decoder = new TextDecoder();
        const word = offset => header.getUint32(offset, true);
        const text = (offset, length) => decoder.decode(new Uint8Array(data, offset, length));
        const manifest = JSON.parse(text(word(16), word(20)));
        const shader = name => manifest.techniques[0].passes.find(pass => pass.name === name).shaders.find(code => code.backend === 'webgpu');
        const kinds = { ConstantBuffer: 0, StorageBuffer: 1, ReadWriteStorageBuffer: 2, StorageImageRgba8: 3 };
        const pipeline = code => {
            for (const [i, parameter] of code.parameters.entries()) {
                const kind = parameter.type === 'StorageImageRgba8' && !parameter.writeOnly ? 4 : kinds[parameter.type];
                signed.set([parameter.space, parameter.binding, kind, parameter.size], i * 4);
            }
            return api.compute.createPipeline(text(word(24) + code.dataOffset, code.dataLength), code.entryPoint, 0, code.parameters.length);
        };
        const bind = (id, code, resources) => {
            for (const [i, parameter] of code.parameters.entries())
                signed.set([parameter.space, parameter.binding, resources[parameter.name], parameter.type === 'StorageImageRgba8' ? 1 : 0], i * 4);
            return api.compute.createBindings(id, 0, code.parameters.length);
        };

        const count = 129, bufferSize = count * 4, storageImage = 1, drawingTarget = 2;
        const constants = api.compute.allocateBuffer(16, true);
        const input = api.compute.allocateBuffer(bufferSize, false);
        const intermediate = api.compute.allocateBuffer(bufferSize, false);
        if (!api.allocateStorageTexture(storageImage, 4, 4) || !api.allocateTexture(drawingTarget, 8, 4))
            throw new Error('Cannot allocate WebGPU test textures.');
        unsigned.set([count, 0, 0, 0], 0);
        api.compute.writeBuffer(constants, 0, 16);
        for (let i = 0; i < count; i++) unsigned[i] = i + 1;
        api.compute.writeBuffer(input, 0, bufferSize);
        const doubleShader = shader('Double'), paintShader = shader('Paint');
        const doublePipeline = pipeline(doubleShader), paintPipeline = pipeline(paintShader);
        const first = bind(doublePipeline, doubleShader, { parameters: constants, inputValues: input, outputValues: intermediate });
        const second = bind(doublePipeline, doubleShader, { parameters: constants, inputValues: intermediate, outputValues: input });
        const firstPaint = bind(paintPipeline, paintShader, { values: intermediate, outputImage: storageImage });
        const secondPaint = bind(paintPipeline, paintShader, { values: input, outputImage: storageImage });

        const draw = left => {
            let vertex = 0;
            for (const [u, v] of [[0, 0], [1, 0], [1, 1], [0, 0], [1, 1], [0, 1]]) {
                floats.set([left + 4 * u, 4 * v, u, v], vertex * 5);
                unsigned[vertex * 5 + 4] = 0xffffffff;
                vertex++;
            }
            heap.fill(0, 256, 256 + 472);
            signed.set([0, 0, drawingTarget, 8, 4, storageImage, 0, 6, 0, 0, 0, 8, 4], 256 / 4);
            api.submitDrawsFromWasm(0, 6, 256, 1);
        };

        const groups = Math.ceil(count / doubleShader.threadGroupSize[0]);
        api.compute.dispatch(doublePipeline, first, groups, 1, 1);
        api.compute.dispatch(paintPipeline, firstPaint, 1, 1, 1);
        draw(0);
        api.compute.dispatch(doublePipeline, second, groups, 1, 1);
        api.compute.dispatch(paintPipeline, secondPaint, 1, 1, 1);
        draw(4);
        api.compute.deleteObject(2, secondPaint);

        if (!await api.compute.readBuffer(input, 0, bufferSize))
            throw new Error('WebGPU compute buffer readback failed.');
        for (let i = 0; i < count; i++)
            if (unsigned[i] !== (i + 1) * 4)
                throw new Error('Incorrect WebGPU compute buffer result at ' + i + ': ' + unsigned[i]);
        if (!await api.readTextureAsync(drawingTarget, 8, 4, 0, 8 * 4 * 4))
            throw new Error('WebGPU compute-to-draw readback failed.');
        for (let i = 0; i < 32; i++) {
            const expected = i % 8 < 4 ? 0xff0000ff : 0xff00ff00;
            if (unsigned[i] !== expected)
                throw new Error('Incorrect WebGPU compute-to-draw pixel at ' + i + ': ' + unsigned[i].toString(16));
        }
        return 'compute readback and same-frame draw passed';
    } finally {
        api.dispose();
        canvas.remove();
    }
}
