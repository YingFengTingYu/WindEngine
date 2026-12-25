import { GraphicsUnavailable } from './wind-graphics.mjs';
import { webGPUMeshes } from './wind-webgpu-mesh.mjs';
import { createWebGPUCompute } from './wind-webgpu-compute.mjs';

export function createWebGPU(getWasmHeapU8) {
    const VERTEX_STRIDE = 20;
    const DRAW_COMMAND_SIZE = 472;
    const UNIFORM_STRIDE = 256;
    const UNIFORM_BINDING_SIZE = 256;
    const MAX_CACHED_UNIFORM_COMMANDS = 256;
    const SHADER_STANDARD = 0;
    const PRIMITIVE_TRIANGLES = 0;
    const PRIMITIVE_LINES = 1;
    const DRAW_MODE_NORMAL = 0;
    const DRAW_MODE_ADDITIVE = 1;
    const DRAW_MODE_MULTIPLY = 2;
    const DRAW_MODE_SCREEN = 3;
    const DRAW_MODE_SOURCE_ALPHA_DESTINATION_ALPHA = 4;

    let canvas = null;
    let adapter = null;
    let device = null;
    let context = null;
    let surfaceFormat = 'bgra8unorm';
    let sampler = null;
    let whiteTexture = null;
    let whiteTextureView = null;
    let vertexBuffer = null;
    let vertexBufferCapacity = 0;
    let uniformBuffer = null;
    let uniformBufferCapacity = 0;
    let uniformScratch = null;
    let clearVertexBuffer = null;
    let standardShaderModule = null;
    let standardBindGroupLayout = null;
    let initialized = false;
    let deviceLost = false;

    const textures = new Map();
    let meshes = null;
    const compute = createWebGPUCompute(() => initialized && !deviceLost ? device : null, getWasmHeapU8,
        id => textures.get(id)?.storage ? textures.get(id) : null, () => meshes?.flush());
    function meshRenderer() {
        requireReady();
        return meshes ??= webGPUMeshes(device, getWasmHeapU8, (id, w, h) => {
            if (id !== 0) return getTarget(id, w, h, null);
            // The canvas may resize between a managed frame and its JS submission.
            const swap = context.getCurrentTexture();
            return getTarget(0, swap.width, swap.height, swap.createView());
        }, textures, whiteTextureView);
    }
    const pipelines = new Map();
    const bindGroups = new Map();
    const renderEffectPrograms = new Map();
    let nextRenderEffectProgramId = 1;

    const standardShaderSource = `
        struct DrawUniforms {
            resolution: vec2f,
            useTexture: f32,
            padding: f32,
        };

        @group(0) @binding(0) var<uniform> uniforms: DrawUniforms;
        @group(0) @binding(1) var textureSampler: sampler;
        @group(0) @binding(2) var sourceTexture: texture_2d<f32>;

        struct VertexInput {
            @location(0) position: vec2f,
            @location(1) texCoord: vec2f,
            @location(2) color: vec4f,
        };

        struct VertexOutput {
            @builtin(position) position: vec4f,
            @location(0) texCoord: vec2f,
            @location(1) color: vec4f,
        };

        @vertex
        fn vertexMain(input: VertexInput) -> VertexOutput {
            var output: VertexOutput;
            let zeroToOne = input.position / uniforms.resolution;
            let clip = zeroToOne * 2.0 - vec2f(1.0, 1.0);
            output.position = vec4f(clip * vec2f(1.0, -1.0), 0.0, 1.0);
            output.texCoord = input.texCoord;
            output.color = input.color;
            return output;
        }

        @fragment
        fn fragmentMain(input: VertexOutput) -> @location(0) vec4f {
            let texel = textureSample(sourceTexture, textureSampler, input.texCoord);
            return select(vec4f(1.0), texel, uniforms.useTexture > 0.5) * input.color;
        }
    `;

    function align(value, alignment) {
        return Math.ceil(value / alignment) * alignment;
    }

    function nextPowerOfTwo(value) {
        let result = 1;
        while (result < value) {
            result *= 2;
        }
        return result;
    }

    function normalizePointer(pointer) {
        const numeric = Number(pointer);
        return numeric < 0 ? numeric >>> 0 : numeric;
    }

    function requireReady() {
        if (!initialized || !device || deviceLost) {
            throw new Error('[WindEngine/WebGPU] The WebGPU device is not available.');
        }
    }

    async function validateShaderModule(module, label) {
        const info = await module.getCompilationInfo();
        const errors = info.messages.filter((message) => message.type === 'error');
        if (errors.length > 0) {
            const details = errors
                .map((message) => `${message.lineNum}:${message.linePos} ${message.message}`)
                .join('\n');
            throw new Error(`${label} WGSL compilation failed:\n${details}`);
        }

        for (const message of info.messages) {
            console.warn(`[WindEngine/WebGPU] ${label} WGSL: ${message.message}`);
        }
    }

    function createTextureResource(width, height, format = 'rgba8unorm', mipLevelCount = 1, storage = false) {
        let usage = GPUTextureUsage.TEXTURE_BINDING | GPUTextureUsage.COPY_DST | GPUTextureUsage.COPY_SRC;
        if (format === 'rgba8unorm') {
            usage |= GPUTextureUsage.RENDER_ATTACHMENT;
        }
        if (storage) usage |= GPUTextureUsage.STORAGE_BINDING;
        const texture = device.createTexture({
            size: { width, height, depthOrArrayLayers: 1 },
            format,
            mipLevelCount,
            usage,
        });
        return { texture, view: texture.createView(), format };
    }

    function removeTextureBindGroups(id) {
        const prefix = `:${id}:`;
        for (const key of bindGroups.keys()) {
            if (key.includes(prefix)) {
                bindGroups.delete(key);
            }
        }
    }

    function allocateTexture(id, width, height, storage = false) {
        requireReady();
        if (id <= 0 || width <= 0 || height <= 0 || width > device.limits.maxTextureDimension2D || height > device.limits.maxTextureDimension2D) {
            return false;
        }
        const previous = textures.get(id);
        if (previous) {
            meshes?.flush();
            meshes?.dropDepth(id);
            previous.texture.destroy();
            previous.multisample?.texture.destroy();
            removeTextureBindGroups(id);
        }
        const resource = createTextureResource(width, height, 'rgba8unorm', 1, storage);
        textures.set(id, {
            id,
            width,
            height,
            storage,
            texture: resource.texture,
            view: resource.view,
            format: resource.format,
            generation: (previous?.generation || 0) + 1,
            cpuData: null,
            readbackPending: false,
        });
        return true;
    }

    function allocateMultisampleTexture(id, width, height) {
        requireReady();
        const limit = device.limits.maxTextureDimension2D;
        if (width > limit || height > limit || !allocateTexture(id, width, height)) return false;
        const entry = textures.get(id);
        const sampleCount = 4;
        try {
            const texture = device.createTexture({
                size: [width, height],
                format: entry.format,
                usage: GPUTextureUsage.RENDER_ATTACHMENT,
                sampleCount,
            });
            entry.multisample = { texture, view: texture.createView(), sampleCount };
            return true;
        } catch (error) {
            deleteTexture(id);
            throw error;
        }
    }

    function deleteTexture(id) {
        meshes?.flush();
        meshes?.dropDepth(id);
        const entry = textures.get(id);
        if (!entry) {
            return;
        }
        entry.texture.destroy();
        entry.multisample?.texture.destroy();
        textures.delete(id);
        removeTextureBindGroups(id);
    }

    function compressedFormatInfo(format) {
        switch (format) {
            case 32:
            case 33:
                return adapter.features.has('texture-compression-etc2')
                    ? { gpu: 'etc2-rgb8unorm', blockWidth: 4, blockHeight: 4, bytes: 8 }
                    : null;
            case 34:
                return adapter.features.has('texture-compression-etc2')
                    ? { gpu: 'etc2-rgba8unorm', blockWidth: 4, blockHeight: 4, bytes: 16 }
                    : null;
            case 35:
                return adapter.features.has('texture-compression-bc')
                    ? { gpu: 'bc1-rgba-unorm', blockWidth: 4, blockHeight: 4, bytes: 8 }
                    : null;
            case 36:
                return adapter.features.has('texture-compression-bc')
                    ? { gpu: 'bc2-rgba-unorm', blockWidth: 4, blockHeight: 4, bytes: 16 }
                    : null;
            case 37:
                return adapter.features.has('texture-compression-bc')
                    ? { gpu: 'bc3-rgba-unorm', blockWidth: 4, blockHeight: 4, bytes: 16 }
                    : null;
            case 160:
                return adapter.features.has('texture-compression-astc')
                    ? { gpu: 'astc-4x4-unorm', blockWidth: 4, blockHeight: 4, bytes: 16 }
                    : null;
            case 161:
                return adapter.features.has('texture-compression-astc')
                    ? { gpu: 'astc-5x5-unorm', blockWidth: 5, blockHeight: 5, bytes: 16 }
                    : null;
            case 162:
                return adapter.features.has('texture-compression-astc')
                    ? { gpu: 'astc-6x6-unorm', blockWidth: 6, blockHeight: 6, bytes: 16 }
                    : null;
            case 163:
                return adapter.features.has('texture-compression-astc')
                    ? { gpu: 'astc-8x8-unorm', blockWidth: 8, blockHeight: 8, bytes: 16 }
                    : null;
            case 165:
                return adapter.features.has('texture-compression-bc')
                    ? { gpu: 'bc7-rgba-unorm', blockWidth: 4, blockHeight: 4, bytes: 16 }
                    : null;
            default:
                return null;
        }
    }

    function isTextureFormatSupported(format) {
        requireReady();
        return compressedFormatInfo(format) !== null || [0, 1, 2, 3, 6, 21, 22, 23].includes(format);
    }

    function convertUploadToRgba(format, source, pixelCount) {
        if (format === 0) {
            return source.slice(0, pixelCount * 4);
        }
        const result = new Uint8Array(pixelCount * 4);
        if (format === 6) {
            for (let index = 0; index < pixelCount; index++) {
                const sourceOffset = index * 4;
                result[sourceOffset] = source[sourceOffset + 2];
                result[sourceOffset + 1] = source[sourceOffset + 1];
                result[sourceOffset + 2] = source[sourceOffset];
                result[sourceOffset + 3] = source[sourceOffset + 3];
            }
            return result;
        }
        if (![1, 2, 3, 21, 22, 23].includes(format)) {
            return null;
        }
        const view = new DataView(source.buffer, source.byteOffset, source.byteLength);
        for (let index = 0; index < pixelCount; index++) {
            const value = view.getUint16(index * 2, true);
            const destination = index * 4;
            if (format === 2 || format === 22) {
                result[destination] = Math.round((((value >>> 11) & 31) * 255) / 31);
                result[destination + 1] = Math.round((((value >>> 5) & 63) * 255) / 63);
                result[destination + 2] = Math.round(((value & 31) * 255) / 31);
                result[destination + 3] = 255;
            } else if (format === 3 || format === 23) {
                result[destination] = Math.round((((value >>> 11) & 31) * 255) / 31);
                result[destination + 1] = Math.round((((value >>> 6) & 31) * 255) / 31);
                result[destination + 2] = Math.round((((value >>> 1) & 31) * 255) / 31);
                result[destination + 3] = (value & 1) !== 0 ? 255 : 0;
            } else {
                result[destination] = ((value >>> 12) & 15) * 17;
                result[destination + 1] = ((value >>> 8) & 15) * 17;
                result[destination + 2] = ((value >>> 4) & 15) * 17;
                result[destination + 3] = (value & 15) * 17;
            }
        }
        return result;
    }

    function ensureEntryFormat(entry, format, blockWidth = 1, blockHeight = 1) {
        if (entry.format === format) {
            return;
        }
        entry.texture.destroy();
        const storageWidth = Math.ceil(entry.width / blockWidth) * blockWidth;
        const storageHeight = Math.ceil(entry.height / blockHeight) * blockHeight;
        const resource = createTextureResource(storageWidth, storageHeight, format);
        entry.texture = resource.texture;
        entry.view = resource.view;
        entry.format = format;
        entry.generation++;
        entry.cpuData = null;
        removeTextureBindGroups(entry.id);
    }

    function writeCpuRegion(entry, rgba, x, y, width, height) {
        if (!entry.cpuData && x === 0 && y === 0 && width === entry.width && height === entry.height)
            entry.cpuData = new Uint8Array(width * height * 4);
        if (!entry.cpuData || rgba.length < width * height * 4) {
            return;
        }
        for (let row = 0; row < height; row++) {
            const sourceOffset = row * width * 4;
            const destinationOffset = ((y + row) * entry.width + x) * 4;
            entry.cpuData.set(rgba.subarray(sourceOffset, sourceOffset + width * 4), destinationOffset);
        }
    }

    const assetFormats = {
        rgba8888: ['rgba8unorm', null, 1, 4],
        bc1: ['bc1-rgba-unorm','texture-compression-bc',4,8],
        bc3: ['bc3-rgba-unorm','texture-compression-bc',4,16],
        bc7: ['bc7-rgba-unorm','texture-compression-bc',4,16],
        bc4: ['bc4-r-unorm','texture-compression-bc',4,8],
        bc5: ['bc5-rg-unorm','texture-compression-bc',4,16],
        'eac-r11': ['eac-r11unorm','texture-compression-etc2',4,8],
        'eac-rg11': ['eac-rg11unorm','texture-compression-etc2',4,16],
        etc1: ['etc2-rgb8unorm','texture-compression-etc2',4,8],
        'etc2-rgba': ['etc2-rgba8unorm','texture-compression-etc2',4,16],
        bc2: ['bc2-rgba-unorm','texture-compression-bc',4,16],
        'bc6h-ufloat': ['bc6h-rgb-ufloat','texture-compression-bc',4,16],
        'bc6h-sfloat': ['bc6h-rgb-float','texture-compression-bc',4,16],
        'etc2-rgb': ['etc2-rgb8unorm','texture-compression-etc2',4,8],
        'etc2-rgba1': ['etc2-rgb8a1unorm','texture-compression-etc2',4,8],
    };
    for (const footprint of ['4x4','5x4','5x5','6x5','6x6','8x5','8x6','8x8','10x5','10x6','10x8','10x10','12x10','12x12']) {
        const [width, height] = footprint.split('x').map(Number);
        assetFormats['astc' + footprint] = ['astc-' + footprint + '-unorm','texture-compression-astc',width,16,height];
    }
    function supportsAssetTexture(encoding, width, height) {
        const format = assetFormats[encoding];
        return !!format && (!format[1] || device.features.has(format[1])) &&
            (width === undefined || (width % format[2] === 0 && height % (format[4] ?? format[2]) === 0));
    }
    function uploadAssetMip(id, encoding, level, levels, width, height, pointer, length) {
        meshes?.flush();
        const description = assetFormats[encoding], heap = getWasmHeapU8(), start = normalizePointer(pointer);
        if (!description || !heap || start > heap.length - length) return false;
        const [format, , blockWidth, bytesPerBlock, blockHeight = blockWidth] = description;
        const columns = Math.ceil(width/blockWidth), rows = Math.ceil(height/blockHeight), pitch = columns*bytesPerBlock;
        if (length !== rows*pitch) return false;
        let entry = textures.get(id);
        if (level === 0) {
            if (entry) deleteTexture(id);
            const resource = createTextureResource(width,height,format,levels);
            entry = {id,width,height,...resource,generation:1,cpuData:null,readbackPending:false};
            textures.set(id,entry);
        }
        const bytes = heap.subarray(start,start+length);
        device.queue.writeTexture({texture:entry.texture,mipLevel:level},bytes,{bytesPerRow:pitch,rowsPerImage:rows},
            {width:columns*blockWidth,height:rows*blockHeight,depthOrArrayLayers:1});
        // Immutable asset reads can reopen their prepared source; no JS mirror is retained.
        return true;
    }

    function uploadTextureFromWasm(id, width, height, format, pointer, byteLength, x, y, uploadWidth, uploadHeight) {
        meshes?.flush();
        requireReady();
        const entry = textures.get(id);
        const heap = getWasmHeapU8();
        const start = normalizePointer(pointer);
        const end = start + Number(byteLength);
        if (!entry || entry.multisample || !heap || entry.width !== width || entry.height !== height || start < 0 || end > heap.byteLength) {
            return false;
        }
        const source = heap.subarray(start, end);
        const compressed = compressedFormatInfo(format);
        if (compressed) {
            ensureEntryFormat(entry, compressed.gpu, compressed.blockWidth, compressed.blockHeight);
            const bytesPerRow = Math.ceil(uploadWidth / compressed.blockWidth) * compressed.bytes;
            device.queue.writeTexture(
                { texture: entry.texture, origin: { x, y, z: 0 } },
                source,
                { bytesPerRow, rowsPerImage: Math.ceil(uploadHeight / compressed.blockHeight) },
                { width: uploadWidth, height: uploadHeight, depthOrArrayLayers: 1 },
            );
            entry.cpuData = null;
            return true;
        }
        // A partial raw write cannot replace a compressed allocation and preserve the surrounding pixels.
        if (entry.format !== 'rgba8unorm' && (x !== 0 || y !== 0 || uploadWidth !== width || uploadHeight !== height)) return false;
        const rgba = convertUploadToRgba(format, source, uploadWidth * uploadHeight);
        if (!rgba) {
            console.warn(`[WindEngine/WebGPU] raw texture format ${format} is not supported by this adapter.`);
            return false;
        }
        ensureEntryFormat(entry, 'rgba8unorm');
        device.queue.writeTexture(
            { texture: entry.texture, origin: { x, y, z: 0 } },
            rgba,
            { bytesPerRow: uploadWidth * 4, rowsPerImage: uploadHeight },
            { width: uploadWidth, height: uploadHeight, depthOrArrayLayers: 1 },
        );
        writeCpuRegion(entry, rgba, x, y, uploadWidth, uploadHeight);
        return true;
    }

    function readTextureFromWasm(id, width, height, pointer, byteLength) {
        meshes?.flush();
        const entry = textures.get(id);
        const heap = getWasmHeapU8();
        const start = normalizePointer(pointer);
        const required = width * height * 4;
        if (
            !entry ||
            !entry.cpuData ||
            !heap ||
            entry.width !== width ||
            entry.height !== height ||
            byteLength < required ||
            start + required > heap.byteLength
        ) {
            return false;
        }
        heap.set(entry.cpuData, start);
        return true;
    }

    function ensureVertexBuffer(requiredBytes) {
        if (vertexBuffer && vertexBufferCapacity >= requiredBytes) {
            return;
        }
        vertexBuffer?.destroy();
        vertexBufferCapacity = Math.max(65536, nextPowerOfTwo(requiredBytes));
        vertexBuffer = device.createBuffer({
            size: vertexBufferCapacity,
            usage: GPUBufferUsage.VERTEX | GPUBufferUsage.COPY_DST,
        });
    }

    function ensureUniformBuffer(requiredBytes) {
        if (uniformBuffer && uniformBufferCapacity >= requiredBytes) {
            return;
        }
        uniformBuffer?.destroy();
        uniformBufferCapacity = Math.max(UNIFORM_STRIDE * 256, nextPowerOfTwo(requiredBytes));
        uniformBuffer = device.createBuffer({
            size: uniformBufferCapacity,
            usage: GPUBufferUsage.UNIFORM | GPUBufferUsage.COPY_DST,
        });
        bindGroups.clear();
    }

    function blendState(drawMode) {
        if (drawMode === 'replace') {
            return undefined;
        }
        if (drawMode === DRAW_MODE_MULTIPLY) {
            return {
                color: { srcFactor: 'dst', dstFactor: 'one-minus-src-alpha', operation: 'add' },
                alpha: { srcFactor: 'one', dstFactor: 'one-minus-src-alpha', operation: 'add' },
            };
        }
        if (drawMode === DRAW_MODE_SOURCE_ALPHA_DESTINATION_ALPHA) {
            return {
                color: { srcFactor: 'one', dstFactor: 'dst-alpha', operation: 'add' },
                alpha: { srcFactor: 'src-alpha', dstFactor: 'dst-alpha', operation: 'add' },
            };
        }
        if (drawMode === DRAW_MODE_SCREEN) {
            return {
                color: { srcFactor: 'one', dstFactor: 'one-minus-src', operation: 'add' },
                alpha: { srcFactor: 'one', dstFactor: 'one-minus-src-alpha', operation: 'add' },
            };
        }
        const destination = drawMode === DRAW_MODE_ADDITIVE ? 'one' : 'one-minus-src-alpha';
        return {
            color: { srcFactor: 'one', dstFactor: destination, operation: 'add' },
            alpha: { srcFactor: 'one', dstFactor: destination, operation: 'add' },
        };
    }

    function createRenderEffectProgram(vertexShaderSource, vertexEntryPoint, fragmentShaderSource, fragmentEntryPoint) {
        requireReady();
        const id = nextRenderEffectProgramId++;
        const resources = new Map();
        for (const [source, visibility] of [[vertexShaderSource, GPUShaderStage.VERTEX], [fragmentShaderSource, GPUShaderStage.FRAGMENT]]) {
            for (const match of source.matchAll(/((?:@\w+\s*\([^)]*\)\s*)+)var\s*(<\s*uniform\s*>)?\s+\w+\s*:\s*([^;]+);/g)) {
                const index = match[1].match(/@binding\s*\(\s*(\d+)\s*\)/);
                if (!index) continue;
                if (!/@group\s*\(\s*0\s*\)/.test(match[1])) throw new Error('WindFX resources must be in group zero.');
                const binding = Number(index[1]);
                const type = match[2] ? 'buffer' : match[3].trim() === 'sampler' ? 'sampler' : /^texture_2d\s*</.test(match[3]) ? 'texture' : null;
                if (!type) throw new Error('Unsupported WindFX resource ' + match[3]);
                const previous = resources.get(binding);
                if (previous && previous.type !== type) throw new Error('Incompatible WindFX resources share binding ' + binding);
                resources.set(binding, { binding, type, visibility: visibility | (previous?.visibility || 0) });
            }
        }
        const bindings = [...resources.values()].sort((a,b) => a.binding - b.binding);
        const layout = device.createBindGroupLayout({ entries: bindings.map(({binding, type, visibility}) => ({
            binding, visibility, [type]: type === 'buffer' ? { type: 'uniform', hasDynamicOffset: true, minBindingSize: UNIFORM_BINDING_SIZE } : {}
        })) });
        if (bindings.filter(r => r.type === 'buffer').length > 1) throw new Error('WindFX supports one packed uniform block.');
        renderEffectPrograms.set(id, {
            bindings, layout, hasUniforms: bindings.some(r => r.type === 'buffer'),
            vertexModule: device.createShaderModule({ code: vertexShaderSource }),
            vertexEntryPoint,
            fragmentModule: device.createShaderModule({ code: fragmentShaderSource }),
            fragmentEntryPoint,
        });
        return id;
    }

    function deleteRenderEffectProgram(id) {
        renderEffectPrograms.delete(id);
        for (const key of pipelines.keys()) {
            if (key.startsWith(`${id}:`)) {
                pipelines.delete(key);
            }
        }

        for (const key of bindGroups.keys()) {
            if (key.startsWith(`${id}:`)) {
                bindGroups.delete(key);
            }
        }
    }

    function getPipeline(shaderType, primitiveType, drawMode, targetFormat, targetCount = 1, sampleCount = 1) {
        const key = `${shaderType}:${primitiveType}:${drawMode}:${targetFormat}:${targetCount}:${sampleCount}`;
        let pipeline = pipelines.get(key);
        if (pipeline) {
            return pipeline;
        }
        const effectProgram = shaderType > SHADER_STANDARD ? renderEffectPrograms.get(shaderType) : null;
        if (shaderType > SHADER_STANDARD && !effectProgram) {
            throw new Error(`[WindEngine/WebGPU] Missing render-effect program ${shaderType}.`);
        }

        const layout = effectProgram?.layout || standardBindGroupLayout;
        const vertexModule = effectProgram?.vertexModule || standardShaderModule;
        const fragmentModule = effectProgram?.fragmentModule || standardShaderModule;
        pipeline = device.createRenderPipeline({
            layout: device.createPipelineLayout({ bindGroupLayouts: [layout] }),
            vertex: {
                module: vertexModule,
                entryPoint: effectProgram?.vertexEntryPoint || 'vertexMain',
                buffers: [
                    {
                        arrayStride: VERTEX_STRIDE,
                        attributes: [
                            { shaderLocation: 0, offset: 0, format: 'float32x2' },
                            { shaderLocation: 1, offset: 8, format: 'float32x2' },
                            { shaderLocation: 2, offset: 16, format: 'unorm8x4' },
                        ],
                    },
                ],
            },
            fragment: {
                module: fragmentModule,
                entryPoint: effectProgram?.fragmentEntryPoint || 'fragmentMain',
                targets: Array.from({ length: targetCount }, () => ({ format: targetFormat, blend: blendState(drawMode), writeMask: GPUColorWrite.ALL })),
            },
            primitive: { topology: primitiveType === PRIMITIVE_LINES ? 'line-list' : 'triangle-list' },
            multisample: { count: sampleCount },
        });
        pipelines.set(key, pipeline);
        return pipeline;
    }

    function getBindGroup(shaderType, textureId, commands, offset, attachments) {
        if (shaderType > SHADER_STANDARD) {
            const program = renderEffectPrograms.get(shaderType);
            let key = shaderType + ':effect';
            const entries = program.bindings.map(({ binding, type }) => {
                let resource;
                if (type === 'buffer') resource = { buffer: uniformBuffer, offset: 0, size: UNIFORM_BINDING_SIZE };
                else if (type === 'sampler') resource = sampler;
                else {
                    if (binding >= 32) throw new Error('WindFX texture binding exceeds the draw command capacity.');
                    const id = commands.getInt32(offset + 344 + binding * 4, true) || (binding === 0 ? textureId : 0);
                    const image = id ? textures.get(id) : null;
                    if (id && (!image || attachments.includes(id))) throw new Error('Invalid WebGPU effect texture ' + id);
                    key += ':' + id + ':' + (image?.generation || 1);
                    resource = image?.view || whiteTextureView;
                }
                return { binding, resource };
            });
            let result = bindGroups.get(key);
            if (!result) {
                result = device.createBindGroup({ layout: program.layout, entries });
                bindGroups.set(key, result);
            }
            return result;
        }
        const entry = textureId === 0 ? null : textures.get(textureId);
        if (textureId !== 0 && !entry) {
            throw new Error(`[WindEngine/WebGPU] Missing texture ${textureId}.`);
        }
        const generation = entry?.generation || 1;
        const key = `${shaderType}:${textureId}:${generation}`;
        let bindGroup = bindGroups.get(key);
        if (bindGroup) {
            return bindGroup;
        }
        bindGroup = device.createBindGroup({
            layout: standardBindGroupLayout,
            entries: [
                      { binding: 0, resource: { buffer: uniformBuffer, offset: 0, size: UNIFORM_BINDING_SIZE } },
                      { binding: 1, resource: sampler },
                      { binding: 2, resource: entry?.view || whiteTextureView },
                  ],
        });
        bindGroups.set(key, bindGroup);
        return bindGroup;
    }

    function getTarget(targetId, width, height, screenView) {
        if (targetId === 0) {
            return { view: screenView, format: surfaceFormat, width, height, entry: null, sampleCount: 1 };
        }
        const entry = textures.get(targetId);
        if (!entry || entry.width !== width || entry.height !== height || entry.format !== 'rgba8unorm') {
            throw new Error(`[WindEngine/WebGPU] Invalid render target ${targetId}.`);
        }
        const multisample = entry.multisample;
        return { view: multisample?.view || entry.view, resolveTarget: multisample ? entry.view : undefined,
            sampleCount: multisample?.sampleCount || 1, format: entry.format, width, height, entry };
    }

    function clampScissor(x, y, width, height, targetWidth, targetHeight) {
        const left = Math.max(0, Math.floor(x));
        const top = Math.max(0, Math.floor(y));
        const right = Math.min(targetWidth, Math.ceil(x + width));
        const bottom = Math.min(targetHeight, Math.ceil(y + height));
        return right > left && bottom > top ? { x: left, y: top, width: right - left, height: bottom - top } : null;
    }

    async function readTextureAsync(id, width, height, pointer, length) {
        meshes?.flush();
        const entry = textures.get(id);
        if (!entry || entry.width !== width || entry.height !== height || length < width*height*4 ||
            entry.format !== 'rgba8unorm') return false;
        const pitch = Math.ceil(width * 4 / 256) * 256;
        const buffer = device.createBuffer({size:pitch * height, usage:GPUBufferUsage.COPY_DST | GPUBufferUsage.MAP_READ});
        try {
            const encoder = device.createCommandEncoder();
            encoder.copyTextureToBuffer({texture:entry.texture}, {buffer,bytesPerRow:pitch}, {width,height});
            device.queue.submit([encoder.finish()]);
            await buffer.mapAsync(GPUMapMode.READ);
            const pixels = new Uint8Array(buffer.getMappedRange());
            const heap = getWasmHeapU8(), start = normalizePointer(pointer);
            if (!heap || start > heap.length-length) return false;
            for (let y=0; y<height; y++) heap.set(pixels.subarray(y*pitch,y*pitch+width*4), start+y*width*4);
            return true;
        } finally { buffer.destroy(); }
    }

    function updateCpuClear(entry, rect, red, green, blue, alpha) {
        if (!entry?.cpuData) {
            return;
        }
        const rgba = [red, green, blue, alpha].map((value) => Math.round(Math.max(0, Math.min(1, value)) * 255));
        for (let row = rect.y; row < rect.y + rect.height; row++) {
            for (let column = rect.x; column < rect.x + rect.width; column++) {
                const offset = (row * entry.width + column) * 4;
                entry.cpuData[offset] = rgba[0];
                entry.cpuData[offset + 1] = rgba[1];
                entry.cpuData[offset + 2] = rgba[2];
                entry.cpuData[offset + 3] = rgba[3];
            }
        }
    }

    function clear(targetId, targetWidth, targetHeight, x, y, width, height, red, green, blue, alpha) {
        meshes?.flush();
        requireReady();
        const rect = clampScissor(x, y, width, height, targetWidth, targetHeight);
        if (!rect) {
            return;
        }
        const screenTexture = targetId === 0 ? context.getCurrentTexture() : null;
        const target = getTarget(targetId, targetWidth, targetHeight, screenTexture?.createView());
        const encoder = device.createCommandEncoder();
        const fullClear = rect.x === 0 && rect.y === 0 && rect.width === targetWidth && rect.height === targetHeight;
        if (fullClear) {
            const pass = encoder.beginRenderPass({
                colorAttachments: [
                    {
                        view: target.view,
                        resolveTarget: target.resolveTarget,
                        clearValue: { r: red, g: green, b: blue, a: alpha },
                        loadOp: 'clear',
                        storeOp: 'store',
                    },
                ],
            });
            pass.end();
        } else {
            const vertices = new ArrayBuffer(VERTEX_STRIDE * 6);
            const view = new DataView(vertices);
            const positions = [
                rect.x,
                rect.y,
                rect.x,
                rect.y + rect.height,
                rect.x + rect.width,
                rect.y + rect.height,
                rect.x,
                rect.y,
                rect.x + rect.width,
                rect.y + rect.height,
                rect.x + rect.width,
                rect.y,
            ];
            const color = [red, green, blue, alpha].map((value) => Math.round(Math.max(0, Math.min(1, value)) * 255));
            for (let index = 0; index < 6; index++) {
                const offset = index * VERTEX_STRIDE;
                view.setFloat32(offset, positions[index * 2], true);
                view.setFloat32(offset + 4, positions[index * 2 + 1], true);
                view.setFloat32(offset + 8, 0, true);
                view.setFloat32(offset + 12, 0, true);
                for (let component = 0; component < 4; component++) {
                    view.setUint8(offset + 16 + component, color[component]);
                }
            }
            device.queue.writeBuffer(clearVertexBuffer, 0, vertices);
            ensureUniformBuffer(UNIFORM_STRIDE);
            const uniformData = new ArrayBuffer(UNIFORM_STRIDE);
            const uniforms = new DataView(uniformData);
            uniforms.setFloat32(0, targetWidth, true);
            uniforms.setFloat32(4, targetHeight, true);
            device.queue.writeBuffer(uniformBuffer, 0, uniformData);
            const pass = encoder.beginRenderPass({
                colorAttachments: [{ view: target.view, resolveTarget: target.resolveTarget, loadOp: 'load', storeOp: 'store' }],
            });
            pass.setPipeline(getPipeline(SHADER_STANDARD, PRIMITIVE_TRIANGLES, 'replace', target.format, 1, target.sampleCount));
            pass.setBindGroup(0, getBindGroup(SHADER_STANDARD, 0), [0]);
            pass.setVertexBuffer(0, clearVertexBuffer);
            pass.setScissorRect(rect.x, rect.y, rect.width, rect.height);
            pass.draw(6);
            pass.end();
        }
        device.queue.submit([encoder.finish()]);
        updateCpuClear(target.entry, rect, red, green, blue, alpha);
    }

    function getUniformScratch(commandCount) {
        if (uniformScratch && commandCount <= uniformScratch.uniformOffsets.length) {
            return uniformScratch;
        }
        const cacheable = commandCount <= MAX_CACHED_UNIFORM_COMMANDS;
        const capacity = cacheable ? nextPowerOfTwo(commandCount) : commandCount;
        const data = new ArrayBuffer(capacity * UNIFORM_STRIDE);
        const scratch = {
            uniforms: new DataView(data),
            uniformWords: new Uint32Array(data),
            uniformOffsets: new Uint32Array(capacity),
        };
        if (cacheable) {
            uniformScratch = scratch;
        }
        return scratch;
    }

    function submitDrawsFromWasm(vertexPointer, vertexCount, commandPointer, commandCount) {
        meshes?.flush();
        requireReady();
        if (vertexCount <= 0 || commandCount <= 0) {
            return;
        }
        const heap = getWasmHeapU8();
        const vertexStart = normalizePointer(vertexPointer);
        const commandStart = normalizePointer(commandPointer);
        const vertexBytes = vertexCount * VERTEX_STRIDE;
        const commandBytes = commandCount * DRAW_COMMAND_SIZE;
        if (!heap || vertexStart + vertexBytes > heap.byteLength || commandStart + commandBytes > heap.byteLength) {
            throw new Error('[WindEngine/WebGPU] A draw batch points outside the WebAssembly heap.');
        }
        ensureVertexBuffer(vertexBytes);
        ensureUniformBuffer(commandCount * UNIFORM_STRIDE);
        device.queue.writeBuffer(vertexBuffer, 0, heap, vertexStart, vertexBytes);

        const commands = new DataView(heap.buffer, heap.byteOffset + commandStart, commandBytes);
        const { uniforms, uniformWords, uniformOffsets } = getUniformScratch(commandCount);
        let uniformCount = 0;
        for (let index = 0; index < commandCount; index++) {
            const commandOffset = index * DRAW_COMMAND_SIZE;
            const uniformOffset = uniformCount * UNIFORM_STRIDE;
            const wordOffset = uniformOffset / 4;
            // 重用候选槽之前清零，避免不同 shader 布局留下尾部参数。
            uniformWords.fill(0, wordOffset, wordOffset + UNIFORM_STRIDE / 4);
            uniforms.setFloat32(uniformOffset, commands.getInt32(commandOffset + 12, true), true);
            uniforms.setFloat32(uniformOffset + 4, commands.getInt32(commandOffset + 16, true), true);
            const shaderType = commands.getInt32(commandOffset, true);
            const textureId = commands.getInt32(commandOffset + 20, true);
            if (shaderType > SHADER_STANDARD) {
                for (let constant = 0; constant < 64; constant++) {
                    // Preserve raw integer bits, including negative values that look like NaNs.
                    uniformWords[wordOffset + constant] = commands.getUint32(commandOffset + 56 + constant * 4, true);
                }
            } else {
                uniforms.setFloat32(uniformOffset + 8, textureId === 0 ? 0 : 1, true);
            }
            let same = uniformCount > 0;
            for (let word = 0; same && word < UNIFORM_STRIDE / 4; word++) {
                same = uniformWords[wordOffset + word] === uniformWords[wordOffset - UNIFORM_STRIDE / 4 + word];
            }
            if (same) {
                uniformOffsets[index] = uniformOffset - UNIFORM_STRIDE;
            } else {
                uniformOffsets[index] = uniformOffset;
                uniformCount++;
            }
        }
        // 仅在本次 queue submission 内复用不可变槽，不跨提交复用地址。
        device.queue.writeBuffer(uniformBuffer, 0, uniforms.buffer, 0, uniformCount * UNIFORM_STRIDE);

        const encoder = device.createCommandEncoder();
        let screenView = null;
        let pass = null;
        let currentTargetId = Number.MIN_SAFE_INTEGER;
        let currentExtras = [];
        let currentTarget = null;
        let appliedBindGroup = null;
        let appliedUniformOffset = -1;
        for (let index = 0; index < commandCount; index++) {
            const offset = index * DRAW_COMMAND_SIZE;
            const shaderType = commands.getInt32(offset, true);
            const primitiveType = commands.getInt32(offset + 4, true);
            const targetId = commands.getInt32(offset + 8, true);
            const targetWidth = commands.getInt32(offset + 12, true);
            const targetHeight = commands.getInt32(offset + 16, true);
            const textureId = commands.getInt32(offset + 20, true);
            const firstVertex = commands.getInt32(offset + 24, true);
            const drawVertexCount = commands.getInt32(offset + 28, true);
            const drawMode = commands.getInt32(offset + 32, true);
            if (firstVertex < 0 || drawVertexCount <= 0 || firstVertex + drawVertexCount > vertexCount) {
                throw new Error(`[WindEngine/WebGPU] Draw command ${index} has an invalid vertex range.`);
            }
            const extraIds = [];
            for (let slot = 1; slot < 8; slot++) {
                const id = commands.getInt32(offset + 312 + slot * 4, true);
                if (!id) break;
                extraIds.push(id);
            }
            if (targetId !== currentTargetId || extraIds.length !== currentExtras.length || extraIds.some((id,i) => currentExtras[i] !== id)) {
                pass?.end();
                if (targetId === 0 && !screenView) {
                    screenView = context.getCurrentTexture().createView();
                }
                currentTarget = getTarget(targetId, targetWidth, targetHeight, screenView);
                pass = encoder.beginRenderPass({
                    colorAttachments: [currentTarget, ...extraIds.map(id => getTarget(id, targetWidth, targetHeight, screenView))].map(t => {
                        if (t.entry) t.entry.cpuData = null;
                        return { view: t.view, resolveTarget: t.resolveTarget, loadOp: 'load', storeOp: 'store' };
                    }),
                });
                pass.setVertexBuffer(0, vertexBuffer);
                appliedBindGroup = null;
                appliedUniformOffset = -1;
                currentTargetId = targetId;
                currentExtras = extraIds;
                if (currentTarget.entry) {
                    currentTarget.entry.cpuData = null;
                }
            }
            const scissorEnabled = commands.getInt32(offset + 36, true) !== 0;
            const scissor = scissorEnabled
                ? clampScissor(
                      commands.getInt32(offset + 40, true),
                      commands.getInt32(offset + 44, true),
                      commands.getInt32(offset + 48, true),
                      commands.getInt32(offset + 52, true),
                      targetWidth,
                      targetHeight,
                  )
                : { x: 0, y: 0, width: targetWidth, height: targetHeight };
            if (!scissor) {
                continue;
            }
            pass.setScissorRect(scissor.x, scissor.y, scissor.width, scissor.height);
            pass.setPipeline(getPipeline(shaderType, primitiveType, drawMode, currentTarget.format, 1 + extraIds.length, currentTarget.sampleCount));
            const bindGroup = getBindGroup(shaderType, textureId, commands, offset, [targetId, ...extraIds]);
            const uniformOffset = uniformOffsets[index];
            if (appliedBindGroup !== bindGroup || appliedUniformOffset !== uniformOffset) {
                if (shaderType === SHADER_STANDARD || renderEffectPrograms.get(shaderType).hasUniforms) pass.setBindGroup(0, bindGroup, uniformOffsets, index, 1);
                else pass.setBindGroup(0, bindGroup);
                appliedBindGroup = bindGroup;
                appliedUniformOffset = uniformOffset;
            }
            pass.draw(drawVertexCount, 1, firstVertex, 0);
        }
        pass?.end();
        device.queue.submit([encoder.finish()]);
    }

    async function requestDeviceResource(promise, operation) {
        try {
            return await promise;
        } catch (cause) {
            if (cause?.name === 'AbortError' || !(cause instanceof DOMException || cause?.constructor === Error)) throw cause;
            throw new GraphicsUnavailable(operation + ' failed.', { cause });
        }
    }

    function configure(target, configuration) {
        try {
            target.configure(configuration);
        } catch (cause) {
            if (!(cause instanceof DOMException) || cause.name === 'AbortError') throw cause;
            throw new GraphicsUnavailable('WebGPU canvas configuration failed.', { cause });
        }
    }

    async function initialize(element) {
        if (!navigator.gpu) {
            throw new GraphicsUnavailable('WebGPU is not exposed by this browser.');
        }
        canvas = element;
        adapter = await requestDeviceResource(navigator.gpu.requestAdapter({ powerPreference: 'high-performance' }), 'requestAdapter');
        if (!adapter) {
            throw new GraphicsUnavailable('No compatible WebGPU adapter was found.');
        }
        const optionalFeatures = [
            'texture-compression-bc',
            'texture-compression-etc2',
            'texture-compression-astc',
        ].filter((feature) => adapter.features.has(feature));
        device = await requestDeviceResource(adapter.requestDevice({ requiredFeatures: optionalFeatures }), 'requestDevice');
        const acquired = device;
        device.lost.then((info) => {
            if (device !== acquired) return;
            deviceLost = true;
            console.error(`[WindEngine/WebGPU] Device lost: ${info.reason}: ${info.message}`);
        });
        device.addEventListener?.('uncapturederror', (event) => {
            console.error('[WindEngine/WebGPU] Uncaptured validation error.', event.error);
        });
        surfaceFormat = navigator.gpu.getPreferredCanvasFormat();
        sampler = device.createSampler({
            addressModeU: 'clamp-to-edge',
            addressModeV: 'clamp-to-edge',
            magFilter: 'linear',
            minFilter: 'linear',
        });
        const white = createTextureResource(1, 1);
        whiteTexture = white.texture;
        whiteTextureView = white.view;
        device.queue.writeTexture(
            { texture: whiteTexture },
            new Uint8Array([255, 255, 255, 255]),
            { bytesPerRow: 4 },
            { width: 1, height: 1, depthOrArrayLayers: 1 },
        );
        standardShaderModule = device.createShaderModule({ code: standardShaderSource });
        await validateShaderModule(standardShaderModule, 'Standard');
        const layoutEntries = [
            {
                binding: 0,
                visibility: GPUShaderStage.VERTEX | GPUShaderStage.FRAGMENT,
                buffer: { type: 'uniform', hasDynamicOffset: true, minBindingSize: UNIFORM_BINDING_SIZE },
            },
            { binding: 1, visibility: GPUShaderStage.FRAGMENT, sampler: { type: 'filtering' } },
            { binding: 2, visibility: GPUShaderStage.FRAGMENT, texture: { sampleType: 'float', viewDimension: '2d' } },
        ];
        standardBindGroupLayout = device.createBindGroupLayout({ entries: layoutEntries });
        clearVertexBuffer = device.createBuffer({
            size: VERTEX_STRIDE * 6,
            usage: GPUBufferUsage.VERTEX | GPUBufferUsage.COPY_DST,
        });
        ensureUniformBuffer(UNIFORM_STRIDE);

        // Acquire the real canvas context last: a canvas cannot switch back to
        // WebGL once getContext("webgpu") succeeds.
        const contextConfiguration = {
            device,
            format: surfaceFormat,
            alphaMode: 'opaque',
            usage: GPUTextureUsage.RENDER_ATTACHMENT | GPUTextureUsage.COPY_SRC,
        };
        const probeContext = document.createElement('canvas').getContext('webgpu');
        if (!probeContext) {
            throw new GraphicsUnavailable('The browser did not provide a WebGPU canvas context.');
        }
        try {
            configure(probeContext, contextConfiguration);
        } finally {
            probeContext.unconfigure();
        }
        if (deviceLost) throw new GraphicsUnavailable('WebGPU device lost during initialization.');

        context = canvas.getContext('webgpu');
        if (!context) {
            throw new GraphicsUnavailable('The canvas did not provide a WebGPU context.');
        }
        configure(context, contextConfiguration);
        initialized = true;
        deviceLost = false;
        clear(0, canvas.width, canvas.height, 0, 0, canvas.width, canvas.height, 0.12, 0.18, 0.13, 1);
        return { backend: 'webgpu' };
    }

    function dispose() {
        meshes?.dispose();
        meshes = null;
        compute.dispose();
        for (const entry of textures.values()) {
            entry.texture.destroy();
            entry.multisample?.texture.destroy();
        }
        textures.clear();
        pipelines.clear();
        bindGroups.clear();
        renderEffectPrograms.clear();
        nextRenderEffectProgramId = 1;
        vertexBuffer?.destroy();
        uniformBuffer?.destroy();
        clearVertexBuffer?.destroy();
        whiteTexture?.destroy();
        try {
            context?.unconfigure();
        } finally {
            device?.destroy();
        }
        initialized = false;
        deviceLost = false;
        canvas = null;
        adapter = null;
        device = null;
        context = null;
        sampler = null;
        whiteTexture = null;
        whiteTextureView = null;
        vertexBuffer = null;
        vertexBufferCapacity = 0;
        uniformBuffer = null;
        uniformBufferCapacity = 0;
        uniformScratch = null;
        clearVertexBuffer = null;
        standardShaderModule = null;
        standardBindGroupLayout = null;
    }

    return {
        get hasCanvasContext() { return context !== null; },
        getMaxTextureSize: () => device?.limits.maxTextureDimension2D ?? 4096,
        getMaxColorTargets: () => device ? Math.min(device.limits.maxColorAttachments, Math.floor(device.limits.maxColorAttachmentBytesPerSample / 4)) : 1,
        isSupported: () => !!navigator.gpu,
        initialize,
        isTextureFormatSupported,
        allocateTexture,
        allocateStorageTexture: (id, width, height) => allocateTexture(id, width, height, true),
        compute,
        allocateMultisampleTexture,
        uploadTextureFromWasm,
        supportsAssetTexture,
        uploadAssetMip,
        readTextureFromWasm,
        readTextureAsync,
        deleteTexture,
        clear,
        meshRenderer,
        submitDrawsFromWasm,
        createRenderEffectProgram,
        deleteRenderEffectProgram,
        flush: () => meshes?.flush(),
        dispose,
    };
}
