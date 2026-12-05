// Run from a loopback origin. Each probe uses the production surface and GPU readback.
import { createBrowserSurface } from '../../src/platforms/WindEngine.Platforms.Web/web/wind-surface.mjs';
import { createWebGPU } from '../../src/platforms/WindEngine.Platforms.Web/web/wind-webgpu.mjs';

export async function probeStaticMesh(backend) {
    const gpu = backend === 'webgpu';
    const heap = new Uint8Array(32768), floats = new Float32Array(heap.buffer), ints = new Int32Array(heap.buffer);
    const canvas = document.createElement('canvas');
    document.body.appendChild(canvas);
    if (backend === 'webgl1') {
        const getContext = canvas.getContext.bind(canvas);
        canvas.getContext = (type,...args) => type === 'webgl2' ? null : getContext(type,...args);
    }
    const api = gpu ? createWebGPU(() => heap) : createBrowserSurface(() => heap);
    const w=32, h=32, target=12, image=15, read=4096;
    function check(ok, message) { if (!ok) throw new Error(backend + ': ' + message); }
    try {
        if (gpu) await api.initialize(canvas);
        else api.initialize(canvas,document.body,{invokeMethodAsync:async () => {}});
        const renderer = api.meshRenderer();
        const triangles = [[-0.87,-0.87],[0.87,-0.87],[0,0.87]];
        for (let i=0;i<3;i++) floats.set([...triangles[i],0,0,0,1,1.25,0.5,1,1,1,1],i*12);
        ints.set([0,1,2],192/4);
        const mesh = renderer.createMesh(0,3,192,3);
        check(api.allocateTexture(target,w,h), 'render target allocation');
        // U=1.25 wraps to .25 (the red texel center), while clamp yields blue.
        heap.set([255,0,0,255,0,0,255,255],320);
        check(api.uploadAssetMip(image,'rgba8888',0,1,2,1,320,8), 'asset upload');
        function draw(z, texture, tint, cutoff=0, region=[0,0,1,1]) {
            floats.set([1,0,0,0, 0,1,0,0, 0,0,1,0, 0,0,z,1, ...tint, ...region,
                cutoff,.25,.5,region[2]===1 ? 0:1],256/4);
            renderer.drawMesh(mesh,target,w,h,texture,256);
        }
        async function center() {
            const ok = gpu ? await api.readTextureAsync(target,w,h,read,w*h*4)
                : api.readTextureFromWasm(target,w,h,read,w*h*4);
            check(ok, 'device readback');
            const mid=read+4*(16*w+16);
            return Array.from(heap.slice(mid,mid+4));
        }
        const clear = gpu ? api.clear : api.clearWebGL;
        const results = {};
        if (renderer.maxInstances > 1) {
            clear(target,w,h,0,0,w,h,0,0,0,1);
            renderer.clearMeshDepth(target,w,h,1);
            floats.set([1,0,0,0, 0,1,0,0, 0,0,1,0, 0,0,.5,1, 1,0,0,1, 0,0,1,1, 0,0,0,0],256/4);
            for (let i=0;i<2;i++) floats.set([.35,0,0,0, 0,.8,0,0, 0,0,1,0, i-.5,0,0,1],512/4+i*16);
            renderer.drawInstances(mesh,target,w,h,0,256,512,2);
            await center();
            for (const x of [8,16,24])
                check(heap[read+4*(16*w+x)] === (x===16 ? 0 : 255),'instance coverage '+x);
            results.instances = 2;
        }
        clear(target,w,h,0,0,w,h,0,0,0,1);
        renderer.clearMeshDepth(target,w,h,1);
        draw(.2,0,[1,0,0,.5],-1);
        draw(.8,0,[0,1,0,.5],-1);
        results.transparent = await center();
        check(Math.abs(results.transparent[0]-64)<=1 && Math.abs(results.transparent[1]-128)<=1 &&
            results.transparent[2]===0 && results.transparent[3]===255,'transparent color/depth: '+results.transparent);
        heap.set([128,0,0,128],336);
        check(api.uploadAssetMip(17,'rgba8888',0,1,1,1,336,4), 'premultiplied asset upload');
        clear(target,w,h,0,0,w,h,0,0,0,1);
        renderer.clearMeshDepth(target,w,h,1);
        draw(.5,17,[1,1,1,1],-1);
        results.translucentTexture = await center();
        check(results.translucentTexture.join() === '128,0,0,255', 'premultiplied source: '+results.translucentTexture);
        for (const reverse of [false,true]) {
            clear(target,w,h,0,0,w,h,0,0,0,1);
            renderer.clearMeshDepth(target,w,h,1);
            const near=()=>draw(.2,image,[1,1,1,1]);
            const far=()=>draw(.8,0,[0,1,0,1]);
            if (reverse) { near(); far(); } else { far(); near(); }
            const rgba=await center();
            check(rgba.join() === '255,0,0,255','wrapped red fragment must win in either submission order: '+rgba);
            results[reverse?'nearFirst':'farFirst']=rgba;
        }
        if (!gpu && canvas.getContext('webgl2')) {
            for (const nearFirst of [false, true]) {
                renderer.clearMeshDepth(target,w,h,1);
                const near = () => draw(.500002,image,[1,1,1,1]);
                const far = () => draw(.500004,0,[0,1,0,1]);
                if (nearFirst) { near(); far(); } else { far(); near(); }
                check((await center()).join() === '255,0,0,255','WebGL2 24-bit depth distinguishes nearby surfaces');
            }
            results.depth24 = true;
        }
        renderer.clearMeshDepth(target,w,h,1);
        draw(.8,0,[0,1,0,1]);
        draw(.2,image,[1,1,1,0],.5);
        check((await center()).join()==='0,255,0,255', 'masked fragment modified depth/color');
        draw(.3,image,[1,1,1,1],0,[.5,0,.5,1]);
        check((await center()).join()==='0,0,255,255','atlas region sampled neighboring texels');
        draw(.2,0,[0,1,0,.6],.5);
        check((await center()).join()==='0,255,0,255','visible cutout must be opaque for subsequent 2D composition');
        // Existing 2D pipeline overlays a white HUD triangle after the 3D pass.
        const dv=new DataView(heap.buffer);
        for (const [i,[x,y]] of [[0,[0,32]],[1,[32,32]],[2,[16,0]]]) {
            const base=512+i*20;
            dv.setFloat32(base,x,true); dv.setFloat32(base+4,y,true);
            dv.setUint32(base+16,0xffffffff,true);
        }
        ints.set([0,0,target,w,h,0,0,3,0,0,0,0,0,0],640/4);
        api.submitDrawsFromWasm(512,3,640,1);
        results.hud=await center();
        check(results.hud.join()==='255,255,255,255','2D HUD overlay: '+results.hud);
        // A shared dynamic mesh can change twice in the same frame. Each draw must keep its vertices.
        clear(target,w,h,0,0,w,h,0,0,0,1);
        renderer.clearMeshDepth(target,w,h,1);
        // Prepared RGB is added after texturing. The normal slot in this fixture carries blue.
        draw(.4, image, [0,0,0,-2]);
        results.vertexFog = await center();
        check(results.vertexFog.join()==='0,0,255,255','fog over textured geometry: '+results.vertexFog);
        const dynamic = renderer.createMesh(0,3,192,3,true);
        clear(target,w,h,0,0,w,h,0,0,0,1);
        renderer.clearMeshDepth(target,w,h,1);
        floats.set([1,0,0,0, 0,1,0,0, 0,0,1,0, 0,0,.5,1, 1,1,1,1, 0,0,1,1, 0,.5,.5,0],256/4);
        for (const side of [-1,1]) {
            for (let i=0;i<3;i++) {
                floats[i*12] = triangles[i][0]*.4 + .5*side;
                floats.set(side < 0 ? [1,0,0,1] : [0,1,0,1],i*12+8);
            }
            renderer.updateMesh(dynamic,0,3);
            renderer.drawMesh(dynamic,target,w,h,0,256);
        }
        await center();
        const pixel = x => heap.slice(read+4*(16*w+x),read+4*(16*w+x+1)).join();
        check(pixel(8)==='255,0,0,255' && pixel(24)==='0,255,0,255','dynamic mesh draw ordering');
        results.dynamicOrder = true;
        renderer.deleteMesh(dynamic);
        const npot = 16;
        heap.set([255,0,0,255, 0,255,0,255, 0,0,255,255],320);
        check(api.uploadAssetMip(npot,'rgba8888',0,1,3,1,320,12), 'NPOT asset upload');
        renderer.clearMeshDepth(target,w,h,1);
        floats.set([1,0,0,0, 0,1,0,0, 0,0,1,0, 0,0,.5,1, 1,1,1,1, 0,0,1,1, 0,1/6,.5,0],256/4);
        renderer.drawMesh(mesh,target,w,h,npot,256);
        results.npot=await center();
        check(Math.abs(results.npot[0]-191)<=1 && Math.abs(results.npot[1]-64)<=1 && results.npot[2]===0,
              'non-power-of-two bilinear repeat: '+results.npot);
        api.deleteTexture(npot);
        // Reallocate the same target id and verify the replacement depth starts at one.
        api.deleteTexture(target);
        check(api.allocateTexture(target,w,h), 'reallocate render target');
        draw(.9,0,[0,1,0,1]);
        check((await center()).join()==='0,255,0,255','reallocated target depth');
        const width = canvas.width, height = canvas.height;
        clear(0,width,height,0,0,width,height,0,0,0,1);
        // Simulate one stale managed size during an asynchronous canvas resize.
        renderer.clearMeshDepth(0,width-1,height-1,1);
        renderer.drawMesh(mesh,0,width,height,0,256);
        if (gpu) api.flush();
        const screenImage = await createImageBitmap(canvas);
        const capture = new OffscreenCanvas(1,1).getContext('2d');
        capture.drawImage(screenImage, width >> 1, height >> 1, 1, 1, 0, 0, 1, 1);
        screenImage.close();
        results.screen = Array.from(capture.getImageData(0,0,1,1).data);
        check(results.screen.join()==='0,255,0,255','screen depth after a pending resize: '+results.screen);
        renderer.deleteMesh(mesh);
        api.deleteTexture(target);
        api.deleteTexture(image);
        return results;
    } finally {
        api.dispose();
        canvas.remove();
    }
}
