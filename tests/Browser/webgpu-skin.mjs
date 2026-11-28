import { webGPUMeshes } from '../../src/platforms/WindEngine.Platforms.Web/web/wind-webgpu-mesh.mjs';

// Run from a secure origin or loopback in a WebGPU-capable browser.
export async function probeWebGPUSkinning() {
    const adapter = await navigator.gpu.requestAdapter();
    if (!adapter) throw new Error('No WebGPU adapter.');
    const device = await adapter.requestDevice();
    const writes = [];
    let submissions = 0;
    const queue = {
        writeBuffer(...args) { writes.push(args[4]); device.queue.writeBuffer(...args); },
        submit(commands) { submissions++; device.queue.submit(commands); },
    };
    const observed = new Proxy(device,{get(object,key) {
        if (key === 'queue') return queue;
        const value = Reflect.get(object,key,object);
        return typeof value === 'function' ? value.bind(object) : value;
    }});
    const width=96, height=48, rowBytes=512, format='rgba8unorm';
    const makeTexture = (size,usage) => device.createTexture({size,format,usage});
    const target = makeTexture([width,height],GPUTextureUsage.RENDER_ATTACHMENT | GPUTextureUsage.COPY_SRC);
    const white = makeTexture([1,1],GPUTextureUsage.TEXTURE_BINDING | GPUTextureUsage.COPY_DST);
    device.queue.writeTexture({texture:white},new Uint8Array([255,255,255,255]),{},[1,1]);
    const readback = device.createBuffer({size:rowBytes*height,usage:GPUBufferUsage.MAP_READ | GPUBufferUsage.COPY_DST});
    const heap = new Uint8Array(32768), floats = new Float32Array(heap.buffer), words = new Uint16Array(heap.buffer);
    const viewport = {width,height,format,view:target.createView()};
    const renderer = webGPUMeshes(observed,()=>heap,()=>viewport,new Map(),white.createView());
    const indices=160, weights=192, constants=288, palette=512;
    const identity=[1,0,0,0, 0,1,0,0, 0,0,1,0, 0,0,0,1];
    const check = (ok,text) => { if (!ok) throw new Error(text); };
    function setTint(r,g,b) {
        floats.set([...identity,r,g,b,1,0,0,1,1,0,0,0,0], constants/4);
    }
    function clear() {
        const e=device.createCommandEncoder();
        e.beginRenderPass({colorAttachments:[{view:viewport.view,loadOp:'clear',storeOp:'store',clearValue:[0,0,0,1]}]}).end();
        device.queue.submit([e.finish()]);
        renderer.clearMeshDepth(0,width,height,1);
    }
    function move(x) {
        // Indices 3,1,0,2 have weights .1,.2,.3,.4. Several single-joint alternatives
        // move the triangle right offscreen. Their four-joint centroid stays at x.
        const offsets=[[-1.2,1.1],[1.5,.6],[-.95,-1.1],[1.6,-2]];
        const blend=[.3,.2,.4,.1];
        const mx=offsets.reduce((v,p,i)=>v+p[0]*blend[i],0), my=offsets.reduce((v,p,i)=>v+p[1]*blend[i],0);
        for (let i=0; i<4; i++) {
            const p=palette/4+i*16;
            floats.set(identity,p);
            floats[p+12]=x+offsets[i][0]-mx;
            floats[p+13]=offsets[i][1]-my;
        }
    }
    async function pixelsAt(xs) {
        renderer.flush();
        const e=device.createCommandEncoder();
        e.copyTextureToBuffer({texture:target},{buffer:readback,bytesPerRow:rowBytes},[width,height]);
        device.queue.submit([e.finish()]);
        await readback.mapAsync(GPUMapMode.READ);
        try {
            const bytes=new Uint8Array(readback.getMappedRange());
            return xs.map(x=>Array.from(bytes.slice(24*rowBytes+x*4,24*rowBytes+x*4+4)).join(','));
        } finally { readback.unmap(); }
    }
    device.pushErrorScope('validation');
    try {
        for (const [i,[x,y]] of [[0,[-.18,-.5]],[1,[.18,-.5]],[2,[0,.5]]])
            floats.set([x,y,.5,0,0,1,0,0,1,1,1,1],i*12);
        new Uint32Array(heap.buffer,indices,3).set([0,1,2]);
        for (let i=0;i<3;i++) {
            words.set([3,1,0,2],(weights+i*24)/2);
            floats.set([.1,.2,.3,.4],(weights+i*24+8)/4);
        }
        const rigid = renderer.createMesh(0,3,indices,3);
        const skin = renderer.createSkinnedMesh(0,3,indices,3,weights,4);
        check(renderer.maxSkinJoints >= 48,'Original skeleton does not fit.');
        clear();
        writes.length=0; submissions=0;
        move(-.55); setTint(1,0,0);
        renderer.drawSkinnedMesh(skin,0,width,height,0,constants,palette,4);
        setTint(0,1,0);
        renderer.drawMesh(rigid,0,width,height,0,constants);
        move(.55); setTint(0,0,1);
        renderer.drawSkinnedMesh(skin,0,width,height,0,constants,palette,4);
        heap.fill(0,palette,palette+4*64); // The caller may reuse the same span immediately.
        const pixels=await pixelsAt([21,35,48,61,74]);
        check(pixels.join('|')==='255,0,0,255|0,0,0,255|0,255,0,255|0,0,0,255|0,0,255,255','Mixed palette pixels: '+pixels);
        const alignment=device.limits.minUniformBufferOffsetAlignment;
        const expectedPaletteBytes=Math.ceil(256/alignment)*alignment+256;
        check(submissions===1 && writes.length===2 && writes[1]===expectedPaletteBytes,'Unexpected palette submissions/uploads: '+writes);
        const mixedWrites=[...writes];
        // A static-only pass must upload constants alone, even after a skinned pass.
        clear(); writes.length=0; submissions=0;
        renderer.drawMesh(rigid,0,width,height,0,constants);
        renderer.flush();
        check(submissions===1 && writes.join()==='112','Rigid draw uploaded joint matrices.');
        // Fill the palette arena with full-size rigs while reusing the last joint.
        // The first draw must survive a split pass and use palette index 255.
        const jointCount=renderer.maxSkinJoints;
        for (let i=0;i<3;i++) {
            words.set([jointCount-1,0,0,0],(weights+i*24)/2);
            floats.set([1,0,0,0],(weights+i*24+8)/4);
        }
        for (let j=0;j<jointCount;j++) floats.set(identity,palette/4+j*16);
        const large=renderer.createSkinnedMesh(0,3,indices,3,weights,jointCount);
        clear(); writes.length=0; submissions=0;
        for (let i=0;i<33;i++) {
            floats[palette/4+(jointCount-1)*16+12]=i===0 ? -.55 : (i===32 ? .55 : 0);
            setTint(i===0 ? 1:0,i>0 && i<32 ? 1:0,i===32 ? 1:0);
            renderer.drawSkinnedMesh(large,0,width,height,0,constants,palette,jointCount);
        }
        check((await pixelsAt([21,48,74])).join('|')==='255,0,0,255|0,255,0,255|0,0,255,255','Palette arena rollover or last joint index.');
        check(submissions===2 && writes.length===4,'Unexpected number of palette arena submissions: '+submissions);
        renderer.deleteMesh(large);
        const validation=await device.popErrorScope();
        check(!validation,validation?.message);
        renderer.deleteMesh(skin); renderer.deleteMesh(rigid);
        return {pixels,mixedWrites,staticUpload:112,maxSkinJoints:renderer.maxSkinJoints,rolloverSubmissions:submissions};
    } finally {
        renderer.dispose(); readback.destroy(); target.destroy(); white.destroy(); device.destroy();
    }
}
