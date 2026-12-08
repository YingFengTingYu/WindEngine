// MeshVertex3D is 48 bytes. BrowserMeshConstants is 28 float32 values.
const stride = 48;
function vertexSource(joints, instanced) { return `
    attribute vec3 position; attribute vec3 additive; attribute vec2 texCoord; attribute vec4 color;
    uniform mat4 wvp; uniform vec4 tint;
    ${instanced ? 'attribute mat4 instanceWorld;' : ''}
    varying vec2 uv; varying vec4 vertexColor; varying vec3 emission;
    ${joints ? `attribute vec4 jointIndices; attribute vec4 weights;
    uniform mat4 skinPalette[${joints}];` : ''}
    void main() {
        vec4 bindPosition = vec4(position, 1.);
        ${joints ? `vec3 p = (skinPalette[int(jointIndices.x)] * bindPosition).xyz * weights.x;
        if (weights.y != 0.) p += (skinPalette[int(jointIndices.y)] * bindPosition).xyz * weights.y;
        if (weights.z != 0.) p += (skinPalette[int(jointIndices.z)] * bindPosition).xyz * weights.z;
        if (weights.w != 0.) p += (skinPalette[int(jointIndices.w)] * bindPosition).xyz * weights.w;
        gl_Position = wvp * vec4(p, 1.);` : instanced ? 'gl_Position = wvp * instanceWorld * bindPosition;' : 'gl_Position = wvp * bindPosition;'}
        gl_Position.z = 2. * gl_Position.z - gl_Position.w;
        uv = texCoord;
        bool prepared = tint.a <= -1.;
        vertexColor = color * vec4(tint.rgb, prepared ? -1.-tint.a : tint.a);
        emission = prepared ? additive : vec3(0.);
    }`; }
const fragmentSource = `
    precision highp float;
    varying vec2 uv; varying vec4 vertexColor; varying vec3 emission;
    uniform sampler2D image; uniform vec4 region; uniform vec4 sampling;
    uniform float manualWrap;
    void main() {
        vec2 size = abs(region.zw);
        vec2 p = region.xy + uv * region.zw;
        vec4 texel;
        if (sampling.w > .5) {
            vec2 local = clamp(fract(uv) * size, sampling.yz, size - sampling.yz);
            texel = texture2D(image, region.xy + sign(region.zw) * local);
        } else if (manualWrap > .5) {
            // WebGL 1 restricts non-power-of-two textures to clamp. Wrap the four
            // neighboring texel centers explicitly to preserve bilinear seams.
            vec2 stepSize = 2. * sampling.yz;
            vec2 pixel = p / stepSize - .5;
            vec2 lo = (floor(pixel) + .5) * stepSize;
            vec2 hi = lo + stepSize;
            vec2 k = fract(pixel);
            texel = mix(mix(texture2D(image,fract(lo)), texture2D(image,fract(vec2(hi.x,lo.y))),k.x),
                        mix(texture2D(image,fract(vec2(lo.x,hi.y))),texture2D(image,fract(hi)),k.x),k.y);
        } else {
            texel = texture2D(image, p);
        }
        vec4 result = texel * vertexColor;
        if (result.a < sampling.x) discard;
        gl_FragColor = sampling.x < 0. ? vec4(result.rgb * vertexColor.a + emission * result.a, result.a) : vec4(result.rgb + emission, 1.);
    }`;

export function webGLMeshes(gl, heapBytes, compile, link, bindTarget, textures, white) {
    function makeProgram(joints, instanced = false) {
        const bindings = [[0, 'position'], [1, 'texCoord'], [2, 'color'], [7, 'additive']];
        if (instanced) bindings.push([3,'instanceWorld']);
        if (joints) bindings.push([3,'jointIndices'], [4,'weights']);
        const vs = compile(gl.VERTEX_SHADER, vertexSource(joints, instanced));
        let fs;
        try { fs = compile(gl.FRAGMENT_SHADER, fragmentSource); }
        catch (error) { gl.deleteShader(vs); throw error; }
        const program = link(vs, fs, bindings);
        const location = name => gl.getUniformLocation(program, name);
        return {program, wvp:location('wvp'), tint:location('tint'), region:location('region'),
            sampling:location('sampling'), manualWrap:location('manualWrap'), palette:joints ? location('skinPalette[0]') : null,
            paletteScratch:joints && !webGL2 ? new Float32Array(joints*16) : null};
    }
    const constants = new Float32Array(28);
    const matrix = constants.subarray(0, 16);
    const tintData = constants.subarray(16,20), regionData = constants.subarray(20,24);
    const samplingData = constants.subarray(24,28);
    const webGL2 = typeof gl.createSampler === 'function';
    const angle = webGL2 ? null : gl.getExtension('ANGLE_instanced_arrays');
    const maxInstances = webGL2 || angle ? 256 : 1;
    let instanceShader, instanceBuffer;
    const divisor = (location, value) => webGL2 ? gl.vertexAttribDivisor(location,value) : angle.vertexAttribDivisorANGLE(location,value);
    const uintIndices = webGL2 || gl.getExtension('OES_element_index_uint');
    const maxSkinJoints = Math.min(65536, Math.max(0, Math.floor((gl.getParameter(gl.MAX_VERTEX_UNIFORM_VECTORS)-5)/4)));
    const standard = makeProgram(0);
    const skinPrograms = new Map();
    const meshes = new Map();
    const depths = new Map();
    let nextId = 1;
    let floats;

    function createSkinnedMesh(vp, vc, ip, ic, wp, jointCount) {
        if (!Number.isInteger(jointCount) || jointCount < 1 || jointCount > maxSkinJoints) return -1;
        if (!skinPrograms.has(jointCount)) {
            try { skinPrograms.set(jointCount, makeProgram(jointCount)); }
            catch (error) {
                if (gl.isContextLost()) throw error;
                console.warn('WebGL skin palette shader unavailable for ' + jointCount + ' joints.', error);
                skinPrograms.set(jointCount, null);
            }
        }
        return skinPrograms.get(jointCount) ? createMesh(vp,vc,ip,ic,false,wp,jointCount) : -1;
    }

    function createMesh(vp, vc, ip, ic, dynamic = false, wp = 0, jointCount = 0) {
        const heap = heapBytes();
        vp >>>= 0; ip >>>= 0; wp >>>= 0;
        if (vc <= 0 || ic <= 0 || vp + vc * stride > heap.length || ip + ic * 4 > heap.length ||
            (jointCount && wp + vc * 24 > heap.length))
            throw new RangeError('Mesh upload exceeds WASM memory.');
        const data = heap.subarray(vp, vp + vc * stride);
        const indices = new Uint32Array(heap.buffer, heap.byteOffset + ip, ic);
        const vb = gl.createBuffer(), ib = gl.createBuffer();
        let type = gl.UNSIGNED_INT;
        const usage = dynamic ? gl.DYNAMIC_DRAW : gl.STATIC_DRAW;
        let remap, scratch, vao;
        let wb;
        try {
            if (!vb || !ib) throw new Error('Could not allocate WebGL mesh buffers.');
            gl.bindBuffer(gl.ARRAY_BUFFER, vb);
            gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, ib);
            if (uintIndices) {
                gl.bufferData(gl.ARRAY_BUFFER, data, usage);
                gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, indices, gl.STATIC_DRAW);
            } else if (indices.every(i => i <= 65535)) {
                gl.bufferData(gl.ARRAY_BUFFER, data, usage);
                gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, Uint16Array.from(indices), gl.STATIC_DRAW);
                type = gl.UNSIGNED_SHORT;
            } else {
                // WebGL 1 without uint indices draws expanded triangle vertices.
                const expanded = new Uint8Array(ic * stride);
                for (let i = 0; i < ic; i++) {
                    const offset = indices[i] * stride;
                    expanded.set(data.subarray(offset, offset + stride), i * stride);
                }
                gl.bufferData(gl.ARRAY_BUFFER, expanded, usage);
                if (dynamic) {
                    remap = indices.slice();
                    scratch = new Uint32Array(expanded.buffer);
                }
                type = 0;
            }
            if (jointCount) {
                wb = gl.createBuffer();
                if (!wb) throw new Error('Could not allocate WebGL skin weights.');
                gl.bindBuffer(gl.ARRAY_BUFFER, wb);
                if (type) gl.bufferData(gl.ARRAY_BUFFER, heap.subarray(wp,wp+vc*24), gl.STATIC_DRAW);
                else {
                    const expanded = new Uint8Array(ic*24);
                    for (let i=0; i<ic; i++) {
                        const start=wp+indices[i]*24;
                        expanded.set(heap.subarray(start,start+24),i*24);
                    }
                    gl.bufferData(gl.ARRAY_BUFFER, expanded, gl.STATIC_DRAW);
                }
            }
            if (webGL2) {
                vao = gl.createVertexArray();
                if (!vao) throw new Error('Could not create WebGL mesh vertex array.');
                gl.bindVertexArray(vao);
                bindVertices(vb, ib, wb);
                gl.bindVertexArray(null);
            }
        } catch (error) {
            if (vao) gl.deleteVertexArray(vao);
            if (wb) gl.deleteBuffer(wb);
            gl.deleteBuffer(vb); gl.deleteBuffer(ib);
            throw error;
        }
        const id = nextId++;
        meshes.set(id, { vb, ib, wb, vao, type, count: ic, dynamicCount: dynamic ? vc : 0, jointCount,
            shader:jointCount ? skinPrograms.get(jointCount) : standard, remap, scratch });
        return id;
    }

    function updateMesh(id, vp, vc) {
        const mesh = meshes.get(id), heap = heapBytes();
        vp >>>= 0;
        if (!mesh || vc <= 0 || vc !== mesh.dynamicCount || vp + vc * stride > heap.length)
            throw new RangeError('Invalid dynamic mesh update.');
        gl.bindBuffer(gl.ARRAY_BUFFER, mesh.vb);
        if (mesh.remap) {
            const words = new Uint32Array(heap.buffer, heap.byteOffset + vp, vc * 12);
            for (let i = 0; i < mesh.remap.length; i++) {
                const source = mesh.remap[i] * 12;
                for (let j = 0; j < 12; j++) mesh.scratch[i * 12 + j] = words[source + j];
            }
            gl.bufferSubData(gl.ARRAY_BUFFER, 0, mesh.scratch);
        } else if (webGL2) gl.bufferSubData(gl.ARRAY_BUFFER, 0, heap, vp, vc * stride);
        else gl.bufferSubData(gl.ARRAY_BUFFER, 0, heap.subarray(vp, vp + vc * stride));
    }

    function deleteMesh(id) {
        const mesh = meshes.get(id);
        if (!mesh) return;
        if (mesh.vao) gl.deleteVertexArray(mesh.vao);
        if (mesh.wb) gl.deleteBuffer(mesh.wb);
        gl.deleteBuffer(mesh.vb);
        gl.deleteBuffer(mesh.ib);
        meshes.delete(id);
    }

    function dropDepth(id) {
        const depth = depths.get(id);
        if (depth) gl.deleteRenderbuffer(depth);
        depths.delete(id);
    }

    function target(id, w, h) {
        bindTarget(id, w, h);
        gl.disable(gl.SCISSOR_TEST);
        gl.depthMask(true);
        const multisample = textures.get(id)?.multisample;
        if (multisample) {
            if (!multisample.depthInitialized) {
                gl.clearDepth(1);
                gl.clear(gl.DEPTH_BUFFER_BIT);
                multisample.depthInitialized = true;
            }
        } else if (id && !depths.has(id)) {
            const depth = gl.createRenderbuffer();
            gl.bindRenderbuffer(gl.RENDERBUFFER, depth);
            gl.renderbufferStorage(gl.RENDERBUFFER, webGL2 ? gl.DEPTH_COMPONENT24 : gl.DEPTH_COMPONENT16, w, h);
            gl.framebufferRenderbuffer(gl.FRAMEBUFFER, gl.DEPTH_ATTACHMENT, gl.RENDERBUFFER, depth);
            if (!depth || gl.checkFramebufferStatus(gl.FRAMEBUFFER) !== gl.FRAMEBUFFER_COMPLETE) {
                gl.deleteRenderbuffer(depth);
                throw new Error('Could not attach WebGL mesh depth buffer.');
            }
            depths.set(id, depth);
            gl.clearDepth(1);
            gl.clear(gl.DEPTH_BUFFER_BIT);
        }
    }

    function clearMeshDepth(id, w, h, depth) {
        target(id, w, h);
        gl.clearDepth(depth);
        gl.clear(gl.DEPTH_BUFFER_BIT);
    }

    function bindVertices(vb, ib, wb) {
        gl.bindBuffer(gl.ARRAY_BUFFER, vb);
        gl.enableVertexAttribArray(0); gl.vertexAttribPointer(0,3,gl.FLOAT,false,stride,0);
        gl.enableVertexAttribArray(1); gl.vertexAttribPointer(1,2,gl.FLOAT,false,stride,24);
        gl.enableVertexAttribArray(7); gl.vertexAttribPointer(7,3,gl.FLOAT,false,stride,12);
        gl.enableVertexAttribArray(2); gl.vertexAttribPointer(2,4,gl.FLOAT,false,stride,32);
        gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, ib);
        if (wb) {
            gl.bindBuffer(gl.ARRAY_BUFFER, wb);
            gl.enableVertexAttribArray(3); gl.vertexAttribPointer(3,4,gl.UNSIGNED_SHORT,false,24,0);
            gl.enableVertexAttribArray(4); gl.vertexAttribPointer(4,4,gl.FLOAT,false,24,8);
        }
    }

    function drawMesh(id, targetId, width, height, imageId, pointer, palettePointer = 0, jointCount = 0, instanceCount = 0) {
        const mesh = meshes.get(id);
        const image = textures.get(imageId);
        if (!mesh || (imageId && !image)) throw new Error('Unknown WebGL mesh or texture.');
        if (mesh.jointCount !== jointCount) throw new RangeError('Palette does not match this WebGL mesh.');
        const heap = heapBytes();
        if (!floats || floats.buffer !== heap.buffer || floats.byteOffset !== heap.byteOffset || floats.byteLength !== heap.byteLength)
            floats = new Float32Array(heap.buffer, heap.byteOffset, heap.byteLength / 4);
        const offset = (pointer >>> 0) / 4;
        if (!Number.isInteger(offset) || offset + 28 > floats.length) throw new RangeError('Invalid mesh constants.');
        for (let i = 0; i < 28; i++) constants[i] = floats[offset + i];
        if (instanceCount && (instanceCount > maxInstances || (palettePointer & 3) ||
            (palettePointer >>> 0)/4 + instanceCount*16 > floats.length)) throw new RangeError('Invalid instance transforms.');
        target(targetId, width, height);
        const {program,wvp,tint,region,sampling,manualWrap,palette,paletteScratch} = instanceCount ? (instanceShader ??= makeProgram(0,true)) : mesh.shader;
        gl.useProgram(program);
        if (jointCount) {
            const start=(palettePointer >>> 0)/4, length=jointCount*16;
            if (!Number.isInteger(start) || start+length > floats.length) throw new RangeError('Invalid skin palette.');
            if (webGL2) gl.uniformMatrix4fv(palette,false,floats,start,length);
            else {
                for (let i=0; i<length; i++) paletteScratch[i]=floats[start+i];
                gl.uniformMatrix4fv(palette,false,paletteScratch);
            }
        }
        gl.uniformMatrix4fv(wvp, false, matrix);
        gl.uniform4fv(tint, tintData);
        gl.uniform4fv(region, regionData);
        gl.uniform4fv(sampling, samplingData);
        const npot = image && ((image.width & (image.width-1)) || (image.height & (image.height-1)));
        const emulate = !webGL2 && npot;
        const wrap = !emulate && !constants[27];
        gl.uniform1f(manualWrap, emulate ? 1 : 0);
        gl.activeTexture(gl.TEXTURE0);
        gl.bindTexture(gl.TEXTURE_2D, image?.texture ?? white);
        const atlasMips = !!constants[27] && image?.mipFilter;
        if (atlasMips) gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR);
        if (wrap) {
            gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.REPEAT);
            gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.REPEAT);
        }
        gl.enable(gl.DEPTH_TEST);
        gl.depthFunc(gl.LEQUAL);
        gl.disable(gl.CULL_FACE);
        const blended = samplingData[0] < 0;
        gl.depthMask(!blended);
        if (blended) {
            gl.enable(gl.BLEND);
            gl.blendFunc(gl.ONE, gl.ONE_MINUS_SRC_ALPHA);
        } else gl.disable(gl.BLEND);
        if (mesh.vao) gl.bindVertexArray(mesh.vao);
        else bindVertices(mesh.vb,mesh.ib,mesh.wb);
        if (instanceCount) {
            instanceBuffer ??= gl.createBuffer();
            gl.bindBuffer(gl.ARRAY_BUFFER,instanceBuffer);
            const start = (palettePointer >>> 0)/4;
            gl.bufferData(gl.ARRAY_BUFFER, floats.subarray(start,start+instanceCount*16), gl.STREAM_DRAW);
            for (let column=0; column<4; column++) {
                gl.enableVertexAttribArray(3+column);
                gl.vertexAttribPointer(3+column,4,gl.FLOAT,false,64,16*column);
                divisor(3+column,1);
            }
            if (webGL2) {
                if (mesh.type) gl.drawElementsInstanced(gl.TRIANGLES,mesh.count,mesh.type,0,instanceCount);
                else gl.drawArraysInstanced(gl.TRIANGLES,0,mesh.count,instanceCount);
            } else if (mesh.type) angle.drawElementsInstancedANGLE(gl.TRIANGLES,mesh.count,mesh.type,0,instanceCount);
            else angle.drawArraysInstancedANGLE(gl.TRIANGLES,0,mesh.count,instanceCount);
            for (let column=0; column<4; column++) {
                divisor(3+column,0);
                gl.disableVertexAttribArray(3+column);
            }
        } else if (mesh.type) gl.drawElements(gl.TRIANGLES,mesh.count,mesh.type,0);
        else gl.drawArrays(gl.TRIANGLES,0,mesh.count);
        if (mesh.vao) gl.bindVertexArray(null);
        else {
            gl.disableVertexAttribArray(7);
            if (mesh.wb) { gl.disableVertexAttribArray(3); gl.disableVertexAttribArray(4); }
        }
        gl.depthMask(true);
        gl.disable(gl.DEPTH_TEST);
        if (wrap) {
            gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE);
            gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);
        }
        if (atlasMips) gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR_MIPMAP_LINEAR);
    }

    function dispose() {
        for (const id of meshes.keys()) deleteMesh(id);
        for (const id of depths.keys()) dropDepth(id);
        if (instanceBuffer) gl.deleteBuffer(instanceBuffer);
        if (instanceShader) gl.deleteProgram(instanceShader.program);
        gl.deleteProgram(standard.program);
        for (const shader of skinPrograms.values()) if (shader) gl.deleteProgram(shader.program);
    }
    function drawInstances(id,target,w,h,image,constants,transforms,count) {
        if (!(count >= 1 && maxInstances > 1)) throw new RangeError('Hardware instancing is unavailable or the count is invalid.');
        drawMesh(id,target,w,h,image,constants,transforms,0,count);
    }
    return { maxInstances,drawInstances, createMesh, updateMesh, deleteMesh, dropDepth, clearMeshDepth, drawMesh, maxSkinJoints,
        createSkinnedMesh, drawSkinnedMesh:drawMesh, dispose };
}
