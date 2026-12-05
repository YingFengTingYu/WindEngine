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
        return result;
    } finally { api.dispose?.(); canvas.remove(); }
}
