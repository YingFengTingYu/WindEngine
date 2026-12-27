const maxSkinJoints = 256; // One 16 KiB uniform binding, supported by core and compatibility WebGPU.
const meshShader = `
struct Constants { wvp: mat4x4f, tint: vec4f, region: vec4f, sampling: vec4f };
@group(0) @binding(0) var<uniform> c: Constants;
@group(0) @binding(1) var repeatSampler: sampler;
@group(0) @binding(2) var image: texture_2d<f32>;
@group(1) @binding(0) var<uniform> joints: array<mat4x4f, ${maxSkinJoints}>;
struct Out {
    @builtin(position) position: vec4f,
    @location(0) uv: vec2f,
    @location(1) color: vec4f,
    @location(2) emission: vec3f
};
fn vertexOut(position: vec4f, uv: vec2f, color: vec4f, additive: vec3f) -> Out {
    var o: Out;
    o.position = c.wvp * position;
    o.uv = uv;
    let prepared = c.tint.a <= -1.;
    o.color = color * vec4f(c.tint.rgb, select(c.tint.a, -1.-c.tint.a, prepared));
    o.emission = select(vec3f(0.), additive, prepared);
    return o;
}
@vertex fn vs(@location(0) position: vec3f, @location(1) uv: vec2f, @location(2) color: vec4f, @location(5) additive: vec3f) -> Out {
    return vertexOut(vec4f(position, 1.), uv, color, additive);
}
@vertex fn vsInstanced(@location(0) position: vec3f, @location(1) uv: vec2f, @location(2) color: vec4f,
                       @location(5) additive: vec3f, @builtin(instance_index) index: u32) -> Out {
    return vertexOut(joints[index] * vec4f(position, 1.), uv, color, additive);
}
@vertex fn vsSkinned(@location(0) position: vec3f, @location(1) uv: vec2f, @location(2) color: vec4f,
                     @location(3) ids: vec4u, @location(4) weights: vec4f) -> Out {
    let p = vec4f(position, 1.);
    let skinned = (joints[ids.x] * p) * weights.x + (joints[ids.y] * p) * weights.y
                + (joints[ids.z] * p) * weights.z + (joints[ids.w] * p) * weights.w;
    return vertexOut(vec4f(skinned.xyz, 1.), uv, color, vec3f(0.));
}
@fragment fn fs(i: Out) -> @location(0) vec4f {
    var texel: vec4f;
    if (c.sampling.w > 0.5) {
        let local = clamp(fract(i.uv) * abs(c.region.zw), c.sampling.yz, abs(c.region.zw) - c.sampling.yz);
        texel = textureSampleLevel(image, repeatSampler, c.region.xy + sign(c.region.zw) * local, 0.);
    } else {
        texel = textureSample(image, repeatSampler, c.region.xy + c.region.zw * i.uv);
    }
    let base = texel * i.color;
    if (base.a < c.sampling.x) { discard; }
    return select(vec4f(base.rgb + i.emission, 1.), vec4f(base.rgb * i.color.a + i.emission * base.a, base.a), c.sampling.x < 0.);
}`;

export function webGPUMeshes(device, heapBytes, getTarget, textures, whiteView) {
    const module = device.createShaderModule({code: meshShader});
    const maxDraws = 128;
    const uniformStride = Math.ceil(112 / device.limits.minUniformBufferOffsetAlignment) * device.limits.minUniformBufferOffsetAlignment;
    const staged = new Uint32Array(maxDraws * uniformStride / 4);
    const uniforms = device.createBuffer({size:staged.byteLength, usage:GPUBufferUsage.UNIFORM | GPUBufferUsage.COPY_DST});
    const dynamicOffset = new Uint32Array(1);
    const paletteOffset = new Uint32Array(1);
    const paletteBindingBytes = maxSkinJoints * 64;
    const paletteCapacity = 512 * 1024;
    const alignment = device.limits.minUniformBufferOffsetAlignment;
    let paletteBuffer, paletteWords, paletteGroup, skinLayout;
    let paletteUsed = 0;
    const sampler = device.createSampler({addressModeU:'repeat',addressModeV:'repeat',
        magFilter:'linear',minFilter:'linear',mipmapFilter:'linear'});
    const layout = device.createBindGroupLayout({entries:[
        {binding:0,visibility:GPUShaderStage.VERTEX | GPUShaderStage.FRAGMENT,buffer:{type:'uniform',minBindingSize:112,hasDynamicOffset:true}},
        {binding:1,visibility:GPUShaderStage.FRAGMENT,sampler:{type:'filtering'}},
        {binding:2,visibility:GPUShaderStage.FRAGMENT,texture:{sampleType:'float'}},
    ]});
    const pipelineLayout = device.createPipelineLayout({bindGroupLayouts:[layout]});
    const groups = new WeakMap(), pipelines = new Map(), skinPipelines = new Map(), depths = new Map(), meshes = new Map();
    let nextId = 1;
    let encoder, pass, targetId, targetWidth, targetHeight, targetFormat, activePipeline, wasmWords;
    let targetSamples = 1;
    let drawCount = 0, batch = 1;

    function flush() {
        if (!pass) return;
        pass.end();
        if (drawCount)
            device.queue.writeBuffer(uniforms,0,staged.buffer,0,(drawCount-1)*uniformStride+112);
        if (paletteUsed)
            device.queue.writeBuffer(paletteBuffer,0,paletteWords.buffer,0,paletteUsed);
        device.queue.submit([encoder.finish()]);
        pass = encoder = null;
        drawCount = paletteUsed = 0;
        activePipeline = null;
        batch++;
    }

    function initializeSkin() {
        if (skinLayout) return;
        const groupLayout = device.createBindGroupLayout({entries:[{binding:0,visibility:GPUShaderStage.VERTEX,
            buffer:{type:'uniform',hasDynamicOffset:true,minBindingSize:paletteBindingBytes}}]});
        // The final dynamic offset must still have room for the entire shader binding,
        // even when a character uses only a few joints. Only occupied bytes are uploaded.
        paletteBuffer = device.createBuffer({size:paletteCapacity+paletteBindingBytes,usage:GPUBufferUsage.UNIFORM | GPUBufferUsage.COPY_DST});
        paletteWords = new Uint32Array(paletteCapacity / 4);
        paletteGroup = device.createBindGroup({layout:groupLayout,entries:[{binding:0,resource:{buffer:paletteBuffer,size:paletteBindingBytes}}]});
        skinLayout = device.createPipelineLayout({bindGroupLayouts:[layout,groupLayout]});
    }

    function pipeline(format, skinned, blended, instanced, sampleCount) {
        const cache = skinned ? skinPipelines : pipelines;
        const key = format + '/' + sampleCount + (blended ? '/blend' : '') + (instanced ? '/instance' : '');
        let result = cache.get(key);
        if (!result) {
            const buffers = [{arrayStride:48,attributes:[
                {shaderLocation:0,offset:0,format:'float32x3'},
                {shaderLocation:1,offset:24,format:'float32x2'},
                {shaderLocation:2,offset:32,format:'float32x4'},
                {shaderLocation:5,offset:12,format:'float32x3'}]}];
            if (skinned) buffers.push({arrayStride:24,attributes:[
                {shaderLocation:3,offset:0,format:'uint16x4'}, {shaderLocation:4,offset:8,format:'float32x4'}]});
            const component = {srcFactor:'one',dstFactor:'one-minus-src-alpha',operation:'add'};
            result = device.createRenderPipeline({
                layout:skinned || instanced ? skinLayout : pipelineLayout,
                vertex:{module,entryPoint:instanced ? 'vsInstanced' : skinned ? 'vsSkinned' : 'vs',buffers},
                fragment:{module,entryPoint:'fs',targets:[{format,blend:blended ? {color:component,alpha:component} : undefined}]},
                primitive:{topology:'triangle-list',cullMode:'none'},
                multisample:{count:sampleCount},
                depthStencil:{format:'depth24plus',depthWriteEnabled:!blended,depthCompare:'less-equal'},
            });
            cache.set(key, result);
        }
        return result;
    }

    function bindGroup(view) {
        let group = groups.get(view);
        if (!group) {
            group = device.createBindGroup({layout, entries:[
                {binding:0,resource:{buffer:uniforms,size:112}}, {binding:1,resource:sampler}, {binding:2,resource:view},
            ]});
            groups.set(view, group);
        }
        return group;
    }

    function createMesh(vp, vc, ip, ic, dynamic = false) {
        const heap = heapBytes();
        vp >>>= 0; ip >>>= 0;
        if (vc <= 0 || ic <= 0 || vp + vc * 48 > heap.length || ip + ic * 4 > heap.length)
            throw new RangeError('Mesh upload exceeds WASM memory.');
        const vb = device.createBuffer({size:vc*48,usage:GPUBufferUsage.VERTEX | GPUBufferUsage.COPY_DST});
        let ib;
        try {
            ib = device.createBuffer({size:ic*4,usage:GPUBufferUsage.INDEX | GPUBufferUsage.COPY_DST});
            device.queue.writeBuffer(vb,0,heap.buffer,heap.byteOffset+vp,vc*48);
            device.queue.writeBuffer(ib,0,heap.buffer,heap.byteOffset+ip,ic*4);
        } catch (error) {
            vb.destroy(); ib?.destroy();
            throw error;
        }
        const id = nextId++;
        meshes.set(id,{vb,ib,count:ic,dynamicCount:dynamic ? vc : 0});
        return id;
    }

    function createSkinnedMesh(vp,vc,ip,ic,wp,jointCount) {
        const heap = heapBytes();
        wp >>>= 0;
        if (!Number.isInteger(jointCount) || jointCount <= 0 || jointCount > maxSkinJoints || wp + vc * 24 > heap.length || (wp & 3))
            throw new RangeError('Invalid WebGPU skin weights or palette size.');
        initializeSkin();
        const id = createMesh(vp,vc,ip,ic);
        const mesh = meshes.get(id);
        try {
            mesh.skinBuffer = device.createBuffer({size:vc*24,usage:GPUBufferUsage.VERTEX | GPUBufferUsage.COPY_DST});
            device.queue.writeBuffer(mesh.skinBuffer,0,heap.buffer,heap.byteOffset+wp,vc*24);
            mesh.jointCount = jointCount;
            return id;
        } catch (error) {
            deleteMesh(id);
            throw error;
        }
    }

    function updateMesh(id,vp,vc) {
        const mesh = meshes.get(id), heap = heapBytes();
        vp >>>= 0;
        if (!mesh || vc <= 0 || vc !== mesh.dynamicCount || vp + vc * 48 > heap.length)
            throw new RangeError('Invalid dynamic mesh update.');
        if (mesh.lastBatch === batch) flush();
        device.queue.writeBuffer(mesh.vb,0,heap.buffer,heap.byteOffset+vp,vc*48);
    }

    function deleteMesh(id) {
        const mesh = meshes.get(id);
        if (!mesh) return;
        if (mesh.lastBatch === batch) flush();
        mesh.vb.destroy();
        mesh.ib.destroy();
        mesh.skinBuffer?.destroy();
        meshes.delete(id);
    }

    function dropDepth(id) {
        depths.get(id)?.texture.destroy();
        depths.delete(id);
    }

    function begin(encoder, target, id, clearValue) {
        const {width:w, height:h} = target;
        let depth = depths.get(id);
        if (!depth || depth.w !== w || depth.h !== h) {
            depth?.texture.destroy();
            const texture = device.createTexture({size:[w,h],format:'depth24plus',usage:GPUTextureUsage.RENDER_ATTACHMENT,
                sampleCount:target.sampleCount});
            depth = {w,h,texture,view:texture.createView()};
            depths.set(id,depth);
            clearValue ??= 1;
        }
        return encoder.beginRenderPass({
            colorAttachments:[{view:target.view,resolveTarget:target.resolveTarget,loadOp:'load',storeOp:'store'}],
            depthStencilAttachment:{view:depth.view,depthStoreOp:'store',
                depthLoadOp:clearValue === undefined ? 'load' : 'clear',depthClearValue:clearValue ?? 1},
        });
    }

    function openPass(id,w,h,clearValue) {
        const target = getTarget(id,w,h);
        encoder = device.createCommandEncoder();
        pass = begin(encoder,target,id,clearValue);
        targetFormat = target.format;
        targetSamples = target.sampleCount;
        targetId = id;
        targetWidth = w;
        targetHeight = h;
    }

    function clearMeshDepth(id,w,h,value) {
        flush();
        openPass(id,w,h,value);
    }

    function drawMesh(id,destination,w,h,imageId,pointer) {
        draw(id,destination,w,h,imageId,pointer,0,0);
    }

    function drawSkinnedMesh(id,destination,w,h,imageId,pointer,palette,jointCount) {
        if (!(jointCount > 0)) throw new RangeError('Expected a nonempty WebGPU skin palette.');
        draw(id,destination,w,h,imageId,pointer,palette,jointCount);
    }

    function drawInstances(id,destination,w,h,imageId,pointer,palette,count) {
        if (!(count >= 1 && count <= maxSkinJoints)) throw new RangeError('Invalid instance count.');
        initializeSkin();
        draw(id,destination,w,h,imageId,pointer,palette,count,true);
    }

    function draw(id,destination,w,h,imageId,pointer,palette,jointCount,instanced=false) {
        const mesh = meshes.get(id);
        const view = imageId ? textures.get(imageId)?.view : whiteView;
        if (!mesh || !view) throw new Error('Unknown WebGPU mesh or texture.');
        const heap = heapBytes(), start = pointer >>> 0;
        if (start + 112 > heap.length || (start & 3)) throw new RangeError('Invalid mesh constants.');
        palette >>>= 0;
        const paletteBytes = jointCount * 64;
        if ((mesh.jointCount ?? 0) !== (instanced ? 0 : jointCount) || (jointCount && ((palette & 3) || palette + paletteBytes > heap.length)))
            throw new RangeError('WebGPU skin palette does not match mesh or WASM memory.');
        let paletteStart = jointCount ? Math.ceil(paletteUsed / alignment) * alignment : 0;
        if (pass && (destination !== targetId || w !== targetWidth || h !== targetHeight || drawCount === maxDraws ||
            paletteStart + paletteBytes > paletteCapacity)) {
            flush();
            paletteStart = 0;
        }
        if (!pass) openPass(destination,w,h);
        if (wasmWords?.buffer !== heap.buffer) wasmWords = new Uint32Array(heap.buffer);
        const offset = drawCount * uniformStride;
        const source = (heap.byteOffset + start) / 4;
        for (let i=0; i<28; i++) staged[offset/4+i] = wasmWords[source+i];
        const desired = pipeline(targetFormat, jointCount > 0 && !instanced, wasmWords[source + 24] === 0xbf800000, instanced, targetSamples);
        if (desired !== activePipeline) {
            pass.setPipeline(desired);
            activePipeline = desired;
        }
        dynamicOffset[0] = offset;
        pass.setBindGroup(0,bindGroup(view),dynamicOffset,0,1);
        pass.setVertexBuffer(0,mesh.vb);
        if (jointCount) {
            const first = (heap.byteOffset + palette) / 4;
            for (let i=0; i<jointCount*16; i++) paletteWords[paletteStart/4+i] = wasmWords[first+i];
            paletteUsed = paletteStart + paletteBytes;
            paletteOffset[0] = paletteStart;
            pass.setBindGroup(1,paletteGroup,paletteOffset,0,1);
            if (!instanced) pass.setVertexBuffer(1,mesh.skinBuffer);
        }
        pass.setIndexBuffer(mesh.ib,'uint32');
        pass.drawIndexed(mesh.count, instanced ? jointCount : 1);
        drawCount++;
        mesh.lastBatch = batch;
        if (destination) textures.get(destination).cpuData = null;
    }

    function dispose() {
        flush();
        for (const id of meshes.keys()) deleteMesh(id);
        for (const id of depths.keys()) dropDepth(id);
        uniforms.destroy();
        paletteBuffer?.destroy();
    }
    return {maxInstances:maxSkinJoints,drawInstances,maxSkinJoints,createMesh,createSkinnedMesh,updateMesh,deleteMesh,clearMeshDepth,drawMesh,drawSkinnedMesh,dropDepth,flush,dispose};
}
