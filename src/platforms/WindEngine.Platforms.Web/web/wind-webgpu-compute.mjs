const limitNames = [
    'maxComputeWorkgroupSizeX', 'maxComputeWorkgroupSizeY', 'maxComputeWorkgroupSizeZ',
    'maxComputeInvocationsPerWorkgroup', 'maxComputeWorkgroupsPerDimension',
    'maxBufferSize', 'maxUniformBufferBindingSize', 'maxStorageBufferBindingSize',
    'maxStorageTexturesPerShaderStage',
];

export function createWebGPUCompute(getDevice, getHeap, getStorageTexture, flushDraws) {
    const buffers = new Map();
    const pipelines = new Map();
    const bindings = new Map();
    let nextId = 1;

    function requireDevice() {
        const device = getDevice();
        if (!device) throw new Error('WebGPU compute device is unavailable.');
        return device;
    }

    function memory(pointer, size) {
        const heap = getHeap(), offset = pointer >>> 0;
        if (!heap || size < 0 || size > heap.byteLength - offset)
            throw new RangeError('Invalid WebGPU compute transfer range.');
        return heap.subarray(offset, offset + size);
    }

    function records(pointer, count) {
        const bytes = memory(pointer, count * 16);
        return new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength);
    }

    function allocateBuffer(size, uniform) {
        const device = requireDevice();
        let usage = GPUBufferUsage.COPY_DST | GPUBufferUsage.COPY_SRC;
        usage |= uniform ? GPUBufferUsage.UNIFORM : GPUBufferUsage.STORAGE;
        const buffer = device.createBuffer({ size, usage });
        const id = nextId++;
        buffers.set(id, buffer);
        return id;
    }

    function writeBuffer(id, pointer, size) {
        const device = requireDevice(), buffer = buffers.get(id);
        if (!buffer || size !== buffer.size) throw new Error('Invalid WebGPU compute buffer upload.');
        flushDraws();
        device.queue.writeBuffer(buffer, 0, memory(pointer, size));
    }

    async function readBuffer(id, pointer, size) {
        const device = requireDevice(), buffer = buffers.get(id);
        if (!buffer || size !== buffer.size) return false;
        flushDraws();
        const readback = device.createBuffer({ size, usage: GPUBufferUsage.COPY_DST | GPUBufferUsage.MAP_READ });
        try {
            const encoder = device.createCommandEncoder();
            encoder.copyBufferToBuffer(buffer, 0, readback, 0, size);
            device.queue.submit([encoder.finish()]);
            await readback.mapAsync(GPUMapMode.READ);
            memory(pointer, size).set(new Uint8Array(readback.getMappedRange()));
            return true;
        } finally {
            readback.destroy();
        }
    }

    function createPipeline(source, entryPoint, pointer, count) {
        const device = requireDevice(), table = records(pointer, count);
        const groups = [];
        for (let i = 0; i < count; i++) {
            const offset = i * 16;
            const group = table.getInt32(offset, true), binding = table.getInt32(offset + 4, true);
            const kind = table.getInt32(offset + 8, true), size = table.getInt32(offset + 12, true);
            if (group < 0 || group >= device.limits.maxBindGroups ||
                binding < 0 || binding >= device.limits.maxBindingsPerBindGroup || kind < 0 || kind > 4)
                throw new RangeError('Invalid WebGPU compute binding layout.');
            const entries = groups[group] ??= [];
            if (entries.some(entry => entry.binding === binding)) throw new Error('Duplicate WebGPU binding.');
            const entry = { binding, visibility: GPUShaderStage.COMPUTE };
            if (kind >= 3) {
                if (kind === 4 && !navigator.gpu.wgslLanguageFeatures?.has('readonly_and_readwrite_storage_textures'))
                    throw new Error('Use a write-only storage image on this WebGPU device.');
                entry.storageTexture = { format: 'rgba8unorm', access: kind === 3 ? 'write-only' : 'read-write' };
            } else {
                entry.buffer = { type: ['uniform', 'read-only-storage', 'storage'][kind], minBindingSize: size };
            }
            entries.push(entry);
        }
        const layouts = Array.from(groups, entries => device.createBindGroupLayout({ entries: entries ?? [] }));
        const layout = device.createPipelineLayout({ bindGroupLayouts: layouts });
        const module = device.createShaderModule({ code: source, label: entryPoint });
        const pipeline = device.createComputePipeline({ layout, compute: { module, entryPoint } });
        const id = nextId++;
        pipelines.set(id, { pipeline, layouts });
        return id;
    }

    function createBindings(pipelineId, pointer, count) {
        const device = requireDevice(), table = records(pointer, count);
        const program = pipelines.get(pipelineId);
        if (!program) throw new Error('Missing WebGPU compute pipeline.');
        const groups = program.layouts.map(() => []);
        const outputs = [];
        for (let i = 0; i < count; i++) {
            const offset = i * 16;
            const group = table.getInt32(offset, true), binding = table.getInt32(offset + 4, true);
            const id = table.getInt32(offset + 8, true), image = table.getInt32(offset + 12, true);
            const texture = image ? getStorageTexture(id) : null;
            const resource = image ? texture?.view : { buffer: buffers.get(id) };
            if (!groups[group] || (image ? !resource : !resource.buffer))
                throw new Error('Invalid WebGPU compute binding resource.');
            if (texture) outputs.push(texture);
            groups[group].push({ binding, resource });
        }
        const sets = program.layouts.map((layout, i) => device.createBindGroup({ layout, entries: groups[i] }));
        const id = nextId++;
        bindings.set(id, { pipelineId, sets, outputs });
        return id;
    }

    function dispatch(pipelineId, bindingId, x, y, z) {
        const device = requireDevice(), program = pipelines.get(pipelineId), bound = bindings.get(bindingId);
        if (!program || bound?.pipelineId !== pipelineId) throw new Error('Missing WebGPU compute pipeline or bindings.');
        flushDraws();
        const encoder = device.createCommandEncoder();
        const pass = encoder.beginComputePass();
        pass.setPipeline(program.pipeline);
        for (let index = 0; index < bound.sets.length; index++) pass.setBindGroup(index, bound.sets[index]);
        pass.dispatchWorkgroups(x, y, z);
        pass.end();
        device.queue.submit([encoder.finish()]);
        for (const entry of bound.outputs) entry.cpuData = null;
    }

    function deleteObject(kind, id) {
        const map = [buffers, pipelines, bindings][kind];
        if (kind === 0) map.get(id)?.destroy();
        map.delete(id);
    }

    function dispose() {
        for (const buffer of buffers.values()) buffer.destroy();
        buffers.clear();
        pipelines.clear();
        bindings.clear();
        nextId = 1;
    }

    return {
        getLimit: index => Math.min(getDevice()?.limits[limitNames[index]] ?? 0, 0x7fffffff),
        allocateBuffer, writeBuffer, readBuffer, createPipeline, createBindings, dispatch, deleteObject, dispose,
    };
}
