import { createBrowserSurface } from '../../src/platforms/WindEngine.Platforms.Web/web/wind-surface.mjs';
import { createWebGPU } from '../../src/platforms/WindEngine.Platforms.Web/web/wind-webgpu.mjs';

export async function probeEffects(backend) {
    const gpu = backend === 'webgpu';
    const heap = new Uint8Array(4096), floats = new Float32Array(heap.buffer), words = new Int32Array(heap.buffer);
    const canvas = document.createElement('canvas');
    const legacy = backend === 'webgl1';
    if (legacy) {
        const original = canvas.getContext.bind(canvas);
        canvas.getContext = (name,...args) => name === 'webgl2' ? null : original(name,...args);
    }
    document.body.appendChild(canvas);
    const api = gpu ? createWebGPU(() => heap) : createBrowserSurface(() => heap);
    try {
        if (gpu) await api.initialize(canvas);
        else api.initialize(canvas, document.body, {invokeMethodAsync: async () => {}});
        if (legacy && api.getMaxColorTargets() < 2) return { maxColorTargets:1 };
        const response = await fetch(new URL('../RenderEffectBlend/TwoTargets.windfx', import.meta.url));
        if (!response.ok) throw new Error('Cannot load compiled TwoTargets effect.');
        const binary = await response.arrayBuffer(), header = new DataView(binary), decoder = new TextDecoder();
        const view = (offset, length) => decoder.decode(new Uint8Array(binary, offset, length));
        const word = offset => header.getUint32(offset, true);
        const manifest = JSON.parse(view(word(16), word(20)));
        const version = gpu ? 0 : api.getApiVersion();
        const stages = manifest.techniques[0].passes[0].shaders.filter(s => s.backend === (gpu ? 'webgpu' : 'webgl')
            && (!s.minimumApiVersion || version >= s.minimumApiVersion) && (!s.maximumApiVersion || version <= s.maximumApiVersion));
        const vertex = stages.find(s => s.stage === 'Vertex'), fragment = stages.find(s => s.stage === 'Fragment');
        const source = shader => view(word(24) + shader.dataOffset, shader.dataLength);
        const layout = fragment.parameters.filter(p => p.type === 'Texture').map(p => [p.name, 'texture', p.binding].join('\t')).join('\n');
        const program = gpu ? api.createRenderEffectProgram(source(vertex), vertex.entryPoint, source(fragment), fragment.entryPoint)
            : api.createRenderEffectProgram(source(vertex), source(fragment), layout);
        api.allocateTexture(1,4,2); api.allocateTexture(2,4,2);
        heap.set([255,0,0,255,0,255,0,255], 2048);
        api.uploadAssetMip(3,'rgba8888',0,1,1,1,2048,4);
        api.uploadAssetMip(4,'rgba8888',0,1,1,1,2052,4);
        for (const [i,p] of [[-1,-1],[3,-1],[-1,3]].entries()) {
            floats.set(p, i*5);
            heap.fill(255,20*i+16,20*i+20);
        }
        for (let i=0;i<2;i++) {
            const base=128+i*472;
            words.set([program,0,1,4,2,i?4:3,0,3,0,1,2*i,0,2,2],base/4);
            words[(base+312)/4+1]=2;
            words[(base+344)/4+(gpu?2:1)]=i?3:4;
        }
        api.submitDrawsFromWasm(0,3,128,2);
        const result=[];
        for (let target=1; target<=2; target++) {
            const ok = gpu ? await api.readTextureAsync(target,4,2,3072,32) : api.readTextureFromWasm(target,4,2,3072,32);
            if (!ok) throw new Error('MRT readback failed.');
            const pixel = k => Array.from(heap.slice(3072+4*k,3076+4*k)).join();
            const first = target === 1 ? '255,0,0,255' : '0,255,0,255', second = target === 1 ? '0,255,0,255' : '255,0,0,255';
            if (pixel(0)!==first || pixel(3)!==second) throw new Error('Wrong MRT target '+target+' '+pixel(0)+' / '+pixel(3));
            result.push([pixel(0),pixel(3)]);
        }
        api.deleteRenderEffectProgram(program);
        // Submit two adjacent draws with native int32 constants. A float conversion
        // loses the low bit of the first value and can canonicalize the second as NaN.
        const integerProgram = gpu
            ? api.createRenderEffectProgram(
                '@vertex fn vs(@location(0) pos:vec2f) -> @builtin(position) vec4f { return vec4f(pos,0,1); }', 'vs',
                '@group(0) @binding(0) var<uniform> id:i32; @fragment fn fs() -> @location(0) vec4f { return vec4f(select(0.,1.,id==16777217),select(0.,1.,id == -2),0,1); }', 'fs')
            : api.createRenderEffectProgram(
                'attribute vec2 in_POSITION0; void main() { gl_Position=vec4(in_POSITION0,0.,1.); }',
                'precision highp float; uniform highp int id; void main() { gl_FragColor=vec4(id==16777217?1.:0.,id == -2?1.:0.,0.,1.); }',
                'id\t1\t0');
        api.allocateTexture(5,4,2);
        for (let i=0;i<2;i++) {
            const base=128+i*472;
            heap.fill(0,base,base+472);
            words.set([integerProgram,0,5,4,2,3,0,3,0,1,2*i,0,2,2,i ? -2 : 16777217],base/4);
        }
        api.submitDrawsFromWasm(0,3,128,2);
        api.deleteRenderEffectProgram(integerProgram);
        const read = gpu ? await api.readTextureAsync(5,4,2,3072,32) : api.readTextureFromWasm(5,4,2,3072,32);
        if (!read || words[768] !== (0xff0000ff | 0) || words[771] !== (0xff00ff00 | 0))
            throw new Error('Integer uniform readback failed: ' + heap.slice(3072,3088));
        return result;
    } finally { api.dispose?.(); canvas.remove(); }
}
