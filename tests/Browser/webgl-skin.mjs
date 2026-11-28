import { createBrowserSurface } from '../../src/platforms/WindEngine.Platforms.Web/web/wind-surface.mjs';

// Production WebGL 1/2 shader versus CPU linear-blend skinning, with identical geometry and depth.
export async function probeWebGLSkin(webgl1) {
    const heap = new Uint8Array(65536), floats = new Float32Array(heap.buffer);
    const ints = new Uint32Array(heap.buffer), shorts = new Uint16Array(heap.buffer);
    const canvas = document.createElement('canvas');
    document.body.append(canvas);
    const webglContext = canvas.getContext.bind(canvas);
    if (webgl1) canvas.getContext = (type,...args) => type === 'webgl2' ? null : webglContext(type,...args);
    const surface = createBrowserSurface(() => heap);
    const vp=0, ip=192, wp=224, constants=320, palette=512, cpu=8192, pixels=16384;
    const width=64, target=31;
    const check = (ok,message) => { if (!ok) throw Error(message); };
    try {
        surface.initialize(canvas,document.body,{invokeMethodAsync:async () => {}});
        const renderer = surface.meshRenderer(), count = Math.min(48, renderer.maxSkinJoints);
        check(count >= 4,'No usable GPU skin palette');
        const points=[[-.5,-.75],[.5,-.75],[0,.75]];
        const influences = [[1,0,0,0],[.25,.5,.25,0],[.125,.25,.375,.25]];
        const slots=[0,1,2,count-1];
        for (let v=0;v<3;v++) {
            floats.set([...points[v],0,0,0,1,0,0,1,1,1,1],vp/4+v*12);
            shorts.set(slots,wp/2+v*12);
            floats.set(influences[v],wp/4+v*6+2);
        }
        ints.set([0,1,2],ip/4);
        const skinned = renderer.createSkinnedMesh(vp,3,ip,3,wp,count);
        check(skinned > 0,'GPU shader rejected the palette');
        check(renderer.createSkinnedMesh(vp,3,ip,3,wp,renderer.maxSkinJoints+1) === -1,'Palette limit');
        const dynamic = renderer.createMesh(vp,3,ip,3,true);
        surface.allocateTexture(target,width,width);
        const pictures=[];
        for (const hardware of [false,true]) {
            surface.clearWebGL(target,width,width,0,0,width,width,0,0,0,1);
            renderer.clearMeshDepth(target,width,width,1);
            for (const side of [-1,1]) {
                for (let j=0;j<count;j++) {
                    const skew = (j%4)*.125;
                    floats.set([.5,skew,0,0,-skew,.75,0,0,0,0,1,0,side*.5,skew*.25,.375,1],palette/4+j*16);
                }
                floats.set([1,0,0,0,0,1,0,0,0,0,1,0,0,0,0,1,side<0?1:0,side>0?1:0,0,1,0,0,1,1,0,.5,.5,0],constants/4);
                if (hardware) renderer.drawSkinnedMesh(skinned,target,width,width,0,constants,palette,count);
                else {
                    for (let v=0;v<3;v++) {
                        const [x,y]=points[v];
                        const out=[0,0,0];
                        for (let i=0;i<4;i++) {
                            const base=palette/4+slots[i]*16;
                            for (let c=0;c<3;c++) out[c] += influences[v][i]*(x*floats[base+c]+y*floats[base+4+c]+floats[base+12+c]);
                        }
                        floats.set([...out,0,0,1,0,0,1,1,1,1],cpu/4+v*12);
                    }
                    renderer.updateMesh(dynamic,cpu,3);
                    renderer.drawMesh(dynamic,target,width,width,0,constants);
                }
            }
            check(surface.readTextureFromWasm(target,width,width,pixels,width*width*4),'GPU readback');
            pictures.push(heap.slice(pixels,pixels+width*width*4));
        }
        let different=0, red=0, green=0;
        for (let p=0;p<pictures[0].length;p+=4) {
            if (pictures[0][p]!==pictures[1][p] || pictures[0][p+1]!==pictures[1][p+1]) different++;
            if (pictures[1][p]) red++;
            if (pictures[1][p+1]) green++;
        }
        check(!different && red>80 && green>80,'Weighted palettes/red-green instances mismatch');
        const gl=webglContext(webgl1?'webgl':'webgl2'), info=gl.getExtension('WEBGL_debug_renderer_info');
        check(gl.getError()===gl.NO_ERROR,'WebGL error');
        return {version:gl.getParameter(gl.VERSION), renderer:info && gl.getParameter(info.UNMASKED_RENDERER_WEBGL),
            maxSkinJoints:renderer.maxSkinJoints, testedJoints:count, different, red, green};
    } finally { surface.dispose(); canvas.remove(); }
}
