import { GraphicsUnavailable } from './wind-graphics.mjs';
import { webGLMeshes } from './wind-webgl-mesh.mjs';

export function createBrowserSurface(getWasmHeapU8) {
    let canvas = null;
    let stage = null;
    let gl = null;
    let drawBuffersExtension = null;
    let externalRendererActive = false;
    let program = null;
    let vertexBuffer = null;
    let renderEffectUniformBuffer = null;
    let uniformValues = new WeakMap();
    let effectUniformBytes = null;
    let whiteTexture = null;
    let status = 'Canvas ready';
    let inputHost = null;
    let inputListenerRemovers = [];
    let textInputElement = null;
    let plainEditor = null;
    let passwordEditor = null;
    let keyboardOptions = {};
    let imeElement = null;
    let textInputEnabled = false;
    let textCompositionActive = false;
    let pendingTextCompositionEnd = null;
    let textInputState = null;
    let textInputPressedKeys = new Set();
    let textInputSession = 0;
    let clipboardPasteRequest = null;
    let pointerButtons = 0;
    const touchPointers = new Set();
    const ignoredMousePointers = new Set();
    let activeMousePointerId = null;
    let touchInputMode = false;
    let positionLocation = -1;
    let texCoordLocation = -1;
    let colorLocation = -1;
    let resolutionLocation = null;
    let textureUniformLocation = null;
    let useTextureUniformLocation = null;
    let currentBlendMode = null;
    let runtimeLoopHost = null;
    let runtimeLoopTimer = null;
    let runtimeAnimationFrame = null;
    let runtimeGeneration = 0;
    let runtimeUseDisplayTiming = null;
    let runtimeDisplayDriven = false;
    let runtimeLoopRunning = false;
    let runtimeLoopFrameMs = 10;
    let runtimeLoopLastTime = 0;
    let runtimeLoopInFlight = false;
    let resizeObserver = null;
    let safeAreaProbe = null;
    let reportedSafeArea = [];
    let resizeAnimationFrame = 0;
    let pixelRatioMediaQuery = null;
    let pixelRatioMediaQueryListener = null;
    let forceNextResizeNotification = false;
    let desiredFullScreen = false;
    let fullScreenRequestInFlight = false;
    let pendingFullScreenRequest = false;
    let surfaceWidth = 800;
    let surfaceHeight = 600;
    let surfaceCssWidth = 800;
    let surfaceCssHeight = 600;
    let surfacePixelRatio = 1;
    const MAX_SURFACE_DIMENSION = 4096;
    const MIN_SURFACE_WIDTH = 320;
    const MIN_SURFACE_HEIGHT = 240;
    const KEY_CODE_UNKNOWN = 0;

    const textures = new Map();
    let pendingResolve = null;
    let meshes = null;
    function meshRenderer() {
        return meshes ??= webGLMeshes(gl, getWasmHeapU8, compileShader, linkProgram, bindWasmTarget, textures, whiteTexture);
    }
    const renderEffectPrograms = new Map();
    let nextRenderEffectProgramId = 1;
    const extensionCache = new Map();
    const WEBGL_VERTEX_STRIDE = 20;
    const WEBGL_DRAW_COMMAND_SIZE = 472;
    const WEBGL_SHADER_STANDARD = 0;
    const WEBGL_PRIMITIVE_TRIANGLES = 0;
    const WEBGL_PRIMITIVE_LINES = 1;
    const DRAW_MODE_NORMAL = 0;
    const DRAW_MODE_ADDITIVE = 1;
    const DRAW_MODE_MULTIPLY = 2;
    const DRAW_MODE_SCREEN = 3;
    const DRAW_MODE_SOURCE_ALPHA_DESTINATION_ALPHA = 4;
    const KEY_CODE_ALIASES = {
        Backspace: 8,
        Tab: 9,
        Enter: 13,
        NumpadEnter: 13,
        ShiftLeft: 160,
        ShiftRight: 161,
        ControlLeft: 17,
        ControlRight: 17,
        AltLeft: 18,
        AltRight: 18,
        Pause: 19,
        CapsLock: 20,
        Escape: 27,
        Space: 32,
        PageUp: 33,
        PageDown: 34,
        End: 35,
        Home: 36,
        ArrowLeft: 37,
        ArrowUp: 38,
        ArrowRight: 39,
        ArrowDown: 40,
        Insert: 45,
        Delete: 46,
        MetaLeft: 91,
        MetaRight: 92,
        ContextMenu: 93,
        NumpadMultiply: 106,
        NumpadAdd: 107,
        NumpadSubtract: 109,
        NumpadDecimal: 110,
        NumpadDivide: 111,
        NumLock: 144,
        ScrollLock: 145,
    };

    function valueOf(object, camel, pascal, fallback) {
        if (!object) {
            return fallback;
        }

        return object[camel] ?? object[pascal] ?? fallback;
    }

    function compileShader(type, source) {
        const shader = gl.createShader(type);
        gl.shaderSource(shader, source);
        gl.compileShader(shader);
        if (!gl.getShaderParameter(shader, gl.COMPILE_STATUS)) {
            const message = gl.getShaderInfoLog(shader);
            gl.deleteShader(shader);
            throw new Error(message || 'Failed to compile WebGL shader.');
        }

        return shader;
    }

    function linkProgram(vertexShader, fragmentShader, attributeBindings = null) {
        const result = gl.createProgram();
        gl.attachShader(result, vertexShader);
        gl.attachShader(result, fragmentShader);
        if (attributeBindings) {
            for (const [location, name] of attributeBindings) {
                gl.bindAttribLocation(result, location, name);
            }
        }

        gl.linkProgram(result);
        gl.deleteShader(vertexShader);
        gl.deleteShader(fragmentShader);
        if (!gl.getProgramParameter(result, gl.LINK_STATUS)) {
            const message = gl.getProgramInfoLog(result);
            gl.deleteProgram(result);
            throw new Error(message || 'Failed to link WebGL program.');
        }

        return result;
    }

    function createRenderEffectProgram(vertexShaderSource, fragmentShaderSource, parameterLayout) {
        if (!gl) {
            throw new Error('[WindEngine/WebGL] No active graphics context.');
        }

        const prepareSource = (source) => source.replace(/layout\s*\(\s*binding\s*=\s*\d+\s*\)\s*/g, '');
        let vertexShader, fragmentShader, effectProgram;
        try {
            vertexShader = compileShader(gl.VERTEX_SHADER, prepareSource(vertexShaderSource));
            fragmentShader = compileShader(gl.FRAGMENT_SHADER, prepareSource(fragmentShaderSource));
            effectProgram = linkProgram(vertexShader, fragmentShader, [
                [0, 'in_POSITION0'],
                [1, 'in_TEXCOORD0'],
                [2, 'in_COLOR0'],
            ]);
        } catch (error) {
            // linkProgram owns both compiled stages. A failed second compilation
            // leaves only the first shader for us to release.
            if (vertexShader && !fragmentShader) gl.deleteShader(vertexShader);
            console.warn('[WindEngine/WebGL] Cannot create effect program.', error);
            return 0;
        }
        const samplers = new Map();
        const uniformCount = gl.getProgramParameter(effectProgram, gl.ACTIVE_UNIFORMS);
        for (let index = 0; index < uniformCount; index++) {
            const uniform = gl.getActiveUniform(effectProgram, index);
            if (uniform && uniform.type === gl.SAMPLER_2D) {
                samplers.set(uniform.name, { location: gl.getUniformLocation(effectProgram, uniform.name), slot: 0 });
            }
        }

        const blockCount = gl.uniformBlockBinding ? gl.getProgramParameter(effectProgram, gl.ACTIVE_UNIFORM_BLOCKS) : 0;
        for (let index = 0; index < blockCount; index++) {
            gl.uniformBlockBinding(effectProgram, index, 1);
        }

        const uniforms = [];
        for (const line of (parameterLayout || '').split('\n')) {
            const fields = line.split('\t');
            if (fields.length !== 3) {
                continue;
            }

            if (fields[1] === 'texture') {
                const sampler = samplers.get(fields[0]);
                if (sampler) sampler.slot = Number(fields[2]);
                continue;
            }
            const location = gl.getUniformLocation(effectProgram, fields[0]);
            const type = Number.parseInt(fields[1], 10);
            const offset = Number.parseInt(fields[2], 10);
            if (location !== null && Number.isInteger(type) && Number.isInteger(offset)) {
                uniforms.push({ location, type, offset });
            }
        }

        const id = nextRenderEffectProgramId++;
        renderEffectPrograms.set(id, { program: effectProgram, samplers, uniforms });
        return id;
    }

    function deleteRenderEffectProgram(id) {
        const entry = renderEffectPrograms.get(id);
        if (!entry) {
            return;
        }

        gl?.deleteProgram(entry.program);
        renderEffectPrograms.delete(id);
    }

    function createProgram() {
        const vertex = compileShader(
            gl.VERTEX_SHADER,
            `
            attribute vec2 a_position; attribute vec2 a_texCoord; attribute vec4 a_color;
            uniform vec2 u_resolution; varying vec2 v_texCoord; varying vec4 v_color;
            void main() { gl_Position = vec4((a_position / u_resolution * 2.0 - 1.0) * vec2(1.0, -1.0), 0.0, 1.0); v_texCoord = a_texCoord; v_color = a_color; }
        `,
        );
        const fragment = compileShader(
            gl.FRAGMENT_SHADER,
            `
            precision mediump float; uniform sampler2D u_texture; uniform float u_useTexture;
            varying vec2 v_texCoord; varying vec4 v_color;
            void main() { gl_FragColor = mix(vec4(1.0), texture2D(u_texture, v_texCoord), u_useTexture) * v_color; }
        `,
        );
        return linkProgram(vertex, fragment);
    }

    function getExtension(names) {
        const key = names.join('|');
        if (extensionCache.has(key)) {
            return extensionCache.get(key);
        }

        for (const name of names) {
            const extension = gl.getExtension(name);
            if (extension) {
                extensionCache.set(key, extension);
                return extension;
            }
        }

        extensionCache.set(key, null);
        return null;
    }

    function getCompressedTextureFormat(format) {
        switch (format) {
            case 30: {
                const ext = getExtension(['WEBGL_compressed_texture_pvrtc', 'WEBKIT_WEBGL_compressed_texture_pvrtc']);
                return ext ? { name: 'PVRTCI4bpp_RGBA', internalFormat: ext.COMPRESSED_RGBA_PVRTC_4BPPV1_IMG } : null;
            }
            case 31: {
                const ext = getExtension(['WEBGL_compressed_texture_pvrtc', 'WEBKIT_WEBGL_compressed_texture_pvrtc']);
                return ext ? { name: 'PVRTCI2bpp_RGBA', internalFormat: ext.COMPRESSED_RGBA_PVRTC_2BPPV1_IMG } : null;
            }
            case 41: {
                const ext = getExtension(['WEBGL_compressed_texture_pvrtc', 'WEBKIT_WEBGL_compressed_texture_pvrtc']);
                return ext ? { name: 'PVRTCII4bpp_RGBA', internalFormat: 0x9138 } : null;
            }
            case 42: {
                const ext = getExtension(['WEBGL_compressed_texture_pvrtc']);
                return ext ? { name: 'PVRTCII2bpp_RGBA', internalFormat: 0x9137 } : null;
            }
            case 32: {
                const ext = getExtension(['WEBGL_compressed_texture_etc1']);
                return ext ? { name: 'ETC1', internalFormat: ext.COMPRESSED_RGB_ETC1_WEBGL } : null;
            }
            case 33: {
                const ext = getExtension(['WEBGL_compressed_texture_etc']);
                return ext || (typeof WebGL2RenderingContext !== 'undefined' && gl instanceof WebGL2RenderingContext)
                    ? { name: 'ETC2_RGB', internalFormat: 0x9274 }
                    : null;
            }
            case 34: {
                const ext = getExtension(['WEBGL_compressed_texture_etc']);
                return ext || (typeof WebGL2RenderingContext !== 'undefined' && gl instanceof WebGL2RenderingContext)
                    ? { name: 'ETC2_RGBA_EAC', internalFormat: 0x9278 }
                    : null;
            }
            case 35: {
                const ext = getExtension(['WEBGL_compressed_texture_s3tc', 'WEBKIT_WEBGL_compressed_texture_s3tc']);
                return ext ? { name: 'BC1_RGB', internalFormat: ext.COMPRESSED_RGB_S3TC_DXT1_EXT } : null;
            }
            case 36: {
                const ext = getExtension(['WEBGL_compressed_texture_s3tc', 'WEBKIT_WEBGL_compressed_texture_s3tc']);
                return ext ? { name: 'BC2_RGBA', internalFormat: ext.COMPRESSED_RGBA_S3TC_DXT3_EXT } : null;
            }
            case 37: {
                const ext = getExtension(['WEBGL_compressed_texture_s3tc', 'WEBKIT_WEBGL_compressed_texture_s3tc']);
                return ext ? { name: 'BC3_RGBA', internalFormat: ext.COMPRESSED_RGBA_S3TC_DXT5_EXT } : null;
            }
            case 38: {
                const ext = getExtension(['WEBGL_compressed_texture_atc']);
                return ext ? { name: 'ATITC_RGB', internalFormat: ext.COMPRESSED_RGB_ATC_WEBGL } : null;
            }
            case 39: {
                const ext = getExtension(['WEBGL_compressed_texture_atc']);
                return ext
                    ? { name: 'ATITC_RGBA_Explicit', internalFormat: ext.COMPRESSED_RGBA_ATC_EXPLICIT_ALPHA_WEBGL }
                    : null;
            }
            case 40: {
                const ext = getExtension(['WEBGL_compressed_texture_atc']);
                return ext
                    ? {
                          name: 'ATITC_RGBA_Interpolate',
                          internalFormat: ext.COMPRESSED_RGBA_ATC_INTERPOLATED_ALPHA_WEBGL,
                      }
                    : null;
            }
            case 160: {
                const ext = getExtension(['WEBGL_compressed_texture_astc']);
                return ext ? { name: 'ASTC4x4', internalFormat: ext.COMPRESSED_RGBA_ASTC_4x4_KHR } : null;
            }
            case 161: {
                const ext = getExtension(['WEBGL_compressed_texture_astc']);
                return ext ? { name: 'ASTC5x5', internalFormat: ext.COMPRESSED_RGBA_ASTC_5x5_KHR } : null;
            }
            case 162: {
                const ext = getExtension(['WEBGL_compressed_texture_astc']);
                return ext ? { name: 'ASTC6x6', internalFormat: ext.COMPRESSED_RGBA_ASTC_6x6_KHR } : null;
            }
            case 163: {
                const ext = getExtension(['WEBGL_compressed_texture_astc']);
                return ext ? { name: 'ASTC8x8', internalFormat: ext.COMPRESSED_RGBA_ASTC_8x8_KHR } : null;
            }
            default:
                return null;
        }
    }

    function getUncompressedTextureFormat(format) {
        switch (format) {
            case 0:
                return {
                    name: 'RGBA8888',
                    internalFormat: gl.RGBA,
                    format: gl.RGBA,
                    type: gl.UNSIGNED_BYTE,
                    bytesPerPixel: 4,
                };
            case 1:
            case 21:
                return {
                    name: 'RGBA4444',
                    internalFormat: gl.RGBA,
                    format: gl.RGBA,
                    type: gl.UNSIGNED_SHORT_4_4_4_4,
                    bytesPerPixel: 2,
                };
            case 2:
            case 22:
                return {
                    name: 'RGB565',
                    internalFormat: gl.RGB,
                    format: gl.RGB,
                    type: gl.UNSIGNED_SHORT_5_6_5,
                    bytesPerPixel: 2,
                };
            case 3:
            case 23:
                return {
                    name: 'RGBA5551',
                    internalFormat: gl.RGBA,
                    format: gl.RGBA,
                    type: gl.UNSIGNED_SHORT_5_5_5_1,
                    bytesPerPixel: 2,
                };
            default:
                return null;
        }
    }

    function getTextureStorageKey(format, data) {
        if (data) {
            const uncompressed = getUncompressedTextureFormat(format);
            if (uncompressed) {
                return `${uncompressed.internalFormat}:${uncompressed.format}:${uncompressed.type}`;
            }

            const compressed = getCompressedTextureFormat(format);
            if (compressed) {
                return `compressed:${compressed.internalFormat}`;
            }
        }

        return `${gl.RGBA}:${gl.RGBA}:${gl.UNSIGNED_BYTE}`;
    }

    function getTextureUploadPixels(data, info) {
        if (!data) {
            return null;
        }

        if (info.type === gl.UNSIGNED_BYTE) {
            return data;
        }

        if ((data.byteLength & 1) !== 0) {
            console.warn(`[WindEngine/WebGL] ${info.name} upload has an odd byte length.`);
            return null;
        }

        if ((data.byteOffset & 1) === 0) {
            return new Uint16Array(data.buffer, data.byteOffset, data.byteLength / 2);
        }

        const aligned = new Uint8Array(data.byteLength);
        aligned.set(data);
        return new Uint16Array(aligned.buffer);
    }

    function checkTextureUploadError(message) {
        const error = gl.getError();
        if (error !== gl.NO_ERROR) {
            console.warn(`${message}; WebGL error ${error}.`);
            return false;
        }

        return true;
    }

    function uploadUncompressedTexture(width, height, format, data, x, y, uploadWidth, uploadHeight) {
        const info = getUncompressedTextureFormat(format);
        if (!info) {
            return false;
        }

        const regionX = x || 0;
        const regionY = y || 0;
        const regionWidth = uploadWidth || width;
        const regionHeight = uploadHeight || height;
        const expectedByteCount = regionWidth * regionHeight * info.bytesPerPixel;
        if (data.byteLength < expectedByteCount) {
            console.warn(
                `[WindEngine/WebGL] ${info.name} upload is too small: ${data.byteLength} < ${expectedByteCount}.`,
            );
            return false;
        }

        const pixels = getTextureUploadPixels(data.subarray(0, expectedByteCount), info);
        if (!pixels) {
            return false;
        }

        discardWebGLErrors();
        gl.pixelStorei(gl.UNPACK_ALIGNMENT, 1);
        gl.pixelStorei(gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL, false);
        gl.texSubImage2D(gl.TEXTURE_2D, 0, regionX, regionY, regionWidth, regionHeight, info.format, info.type, pixels);
        return checkTextureUploadError(
            `[WindEngine/WebGL] Failed to upload raw texture format ${format} (${info.name})`,
        );
    }

    function uploadCompressedTexture(width, height, format, data) {
        const info = getCompressedTextureFormat(format);
        if (!info) {
            console.warn(`[WindEngine/WebGL] Compressed raw texture format ${format} is not supported by this device.`);
            return false;
        }

        discardWebGLErrors();
        gl.pixelStorei(gl.UNPACK_ALIGNMENT, 1);
        gl.compressedTexImage2D(gl.TEXTURE_2D, 0, info.internalFormat, width, height, 0, data);
        return checkTextureUploadError(
            `[WindEngine/WebGL] Failed to upload compressed raw texture format ${format} (${info.name})`,
        );
    }

    function uploadExternalTexture(width, height, format, data, x, y, uploadWidth, uploadHeight) {
        if (getUncompressedTextureFormat(format)) {
            return uploadUncompressedTexture(width, height, format, data, x, y, uploadWidth, uploadHeight);
        }

        return uploadCompressedTexture(width, height, format, data);
    }

    function createTexture(width, height, rgba, format, data, x, y, uploadWidth, uploadHeight) {
        discardWebGLErrors();
        const texture = gl.createTexture();
        if (!texture) {
            return null;
        }

        gl.bindTexture(gl.TEXTURE_2D, texture);
        gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR);
        gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.LINEAR);
        gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE);
        gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);
        gl.pixelStorei(gl.UNPACK_ALIGNMENT, 1);
        gl.pixelStorei(gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL, false);
        const uncompressed = data ? getUncompressedTextureFormat(format) : null;
        if (uncompressed) {
            gl.texImage2D(
                gl.TEXTURE_2D,
                0,
                uncompressed.internalFormat,
                width,
                height,
                0,
                uncompressed.format,
                uncompressed.type,
                null,
            );
            if (
                !checkTextureUploadError(`[WindEngine/WebGL] Failed to allocate ${uncompressed.name} texture storage`)
            ) {
                gl.deleteTexture(texture);
                return null;
            }

            if (!uploadUncompressedTexture(width, height, format, data, x, y, uploadWidth, uploadHeight)) {
                gl.deleteTexture(texture);
                return null;
            }

            return texture;
        }

        if (data) {
            if (uploadCompressedTexture(width, height, format, data)) {
                return texture;
            }

            gl.deleteTexture(texture);
            return null;
        }

        gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, width, height, 0, gl.RGBA, gl.UNSIGNED_BYTE, rgba || null);
        if (!checkTextureUploadError('[WindEngine/WebGL] Failed to allocate texture storage')) {
            gl.deleteTexture(texture);
            return null;
        }

        return texture;
    }

    function ensureTexture(id, width, height, rgba, format, data, x, y, uploadWidth, uploadHeight) {
        const storageKey = getTextureStorageKey(format, data);
        let entry = textures.get(id);
        if (!entry || entry.width !== width || entry.height !== height || entry.storageKey !== storageKey) {
            if (entry) {
                deleteTexture(id);
            }

            const texture = createTexture(width, height, rgba, format, data, x, y, uploadWidth, uploadHeight);
            if (!texture) {
                return null;
            }

            entry = {
                texture,
                framebuffer: null,
                width,
                height,
                storageKey,
            };
            textures.set(id, entry);
            return entry;
        }

        if (data) {
            gl.bindTexture(gl.TEXTURE_2D, entry.texture);
            return uploadExternalTexture(width, height, format, data, x, y, uploadWidth, uploadHeight) ? entry : null;
        }

        if (rgba) {
            gl.bindTexture(gl.TEXTURE_2D, entry.texture);
            discardWebGLErrors();
            gl.pixelStorei(gl.UNPACK_ALIGNMENT, 1);
            gl.pixelStorei(gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL, false);
            gl.texSubImage2D(gl.TEXTURE_2D, 0, 0, 0, width, height, gl.RGBA, gl.UNSIGNED_BYTE, rgba);
            if (!checkTextureUploadError('[WindEngine/WebGL] Failed to upload RGBA texture')) {
                return null;
            }
        }

        return entry;
    }

    function ensureFramebuffer(entry) {
        if (!entry.framebuffer) {
            entry.framebuffer = gl.createFramebuffer();
            gl.bindFramebuffer(gl.FRAMEBUFFER, entry.framebuffer);
            gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_2D, entry.texture, 0);
        }

        return entry.framebuffer;
    }

    function setScissor(x, y, width, height, targetWidth, targetHeight) {
        const left = Math.max(0, Math.floor(x));
        const top = Math.max(0, Math.floor(y));
        const right = Math.min(targetWidth, Math.ceil(x + width));
        const bottom = Math.min(targetHeight, Math.ceil(y + height));
        if (right <= left || bottom <= top) {
            return false;
        }

        gl.enable(gl.SCISSOR_TEST);
        gl.scissor(left, targetHeight - bottom, right - left, bottom - top);
        return true;
    }

    function setBlend(drawMode) {
        gl.enable(gl.BLEND);
        if (currentBlendMode === drawMode) {
            return;
        }

        currentBlendMode = drawMode;
        if (drawMode === DRAW_MODE_ADDITIVE) {
            gl.blendFuncSeparate(gl.ONE, gl.ONE, gl.ONE, gl.ONE);
        } else if (drawMode === DRAW_MODE_MULTIPLY) {
            gl.blendFuncSeparate(gl.DST_COLOR, gl.ONE_MINUS_SRC_ALPHA, gl.ONE, gl.ONE_MINUS_SRC_ALPHA);
        } else if (drawMode === DRAW_MODE_SOURCE_ALPHA_DESTINATION_ALPHA) {
            gl.blendFuncSeparate(gl.ONE, gl.DST_ALPHA, gl.SRC_ALPHA, gl.DST_ALPHA);
        } else if (drawMode === DRAW_MODE_SCREEN) {
            gl.blendFuncSeparate(gl.ONE, gl.ONE_MINUS_SRC_COLOR, gl.ONE, gl.ONE_MINUS_SRC_ALPHA);
        } else {
            gl.blendFuncSeparate(gl.ONE, gl.ONE_MINUS_SRC_ALPHA, gl.ONE, gl.ONE_MINUS_SRC_ALPHA);
        }
    }

    function toByteArray(value) {
        if (!value) {
            return null;
        }

        if (value instanceof Uint8Array) {
            return value;
        }

        if (value instanceof Uint8ClampedArray) {
            return new Uint8Array(value.buffer, value.byteOffset, value.byteLength);
        }

        return new Uint8Array(value);
    }

    function assetPixelFormat(encoding) {
        if (encoding.startsWith('astc')) {
            const ext = getExtension(['WEBGL_compressed_texture_astc']);
            if (!ext) return undefined;
            const hdr = encoding.endsWith('-hdr');
            if (hdr && !ext.getSupportedProfiles().includes('hdr')) return undefined;
            const footprint = encoding.slice(4, hdr ? -4 : undefined);
            return ext['COMPRESSED_RGBA_ASTC_' + footprint + '_KHR'];
        }
        switch (encoding) {
            case 'rgba8888': return gl.RGBA;
            case 'rgba4444': return gl.UNSIGNED_SHORT_4_4_4_4;
            case 'rgba5551': return gl.UNSIGNED_SHORT_5_5_5_1;
            case 'bc2': return getExtension(['WEBGL_compressed_texture_s3tc'])?.COMPRESSED_RGBA_S3TC_DXT3_EXT;
            case 'bc6h-ufloat': return getExtension(['EXT_texture_compression_bptc'])?.COMPRESSED_RGB_BPTC_UNSIGNED_FLOAT_EXT;
            case 'bc6h-sfloat': return getExtension(['EXT_texture_compression_bptc'])?.COMPRESSED_RGB_BPTC_SIGNED_FLOAT_EXT;
            case 'etc2-rgb': return getExtension(['WEBGL_compressed_texture_etc'])?.COMPRESSED_RGB8_ETC2;
            case 'etc2-rgba1': return getExtension(['WEBGL_compressed_texture_etc'])?.COMPRESSED_RGB8_PUNCHTHROUGH_ALPHA1_ETC2;
            case 'atc-rgb': return getExtension(['WEBGL_compressed_texture_atc'])?.COMPRESSED_RGB_ATC_WEBGL;
            case 'atc-rgba-explicit': return getExtension(['WEBGL_compressed_texture_atc'])?.COMPRESSED_RGBA_ATC_EXPLICIT_ALPHA_WEBGL;
            case 'atc-rgba-interpolated': return getExtension(['WEBGL_compressed_texture_atc'])?.COMPRESSED_RGBA_ATC_INTERPOLATED_ALPHA_WEBGL;
            case 'rgb565': return gl.UNSIGNED_SHORT_5_6_5;
            case 'bc1': return getExtension(['WEBGL_compressed_texture_s3tc'])?.COMPRESSED_RGBA_S3TC_DXT1_EXT;
            case 'bc3': return getExtension(['WEBGL_compressed_texture_s3tc'])?.COMPRESSED_RGBA_S3TC_DXT5_EXT;
            case 'bc4': return getExtension(['EXT_texture_compression_rgtc'])?.COMPRESSED_RED_RGTC1_EXT;
            case 'bc5': return getExtension(['EXT_texture_compression_rgtc'])?.COMPRESSED_RED_GREEN_RGTC2_EXT;
            case 'eac-r11': return getExtension(['WEBGL_compressed_texture_etc'])?.COMPRESSED_R11_EAC;
            case 'eac-rg11': return getExtension(['WEBGL_compressed_texture_etc'])?.COMPRESSED_RG11_EAC;
            case 'bc7': return getExtension(['EXT_texture_compression_bptc'])?.COMPRESSED_RGBA_BPTC_UNORM_EXT;
            case 'pvrtc1-2-rgb': return getExtension(['WEBGL_compressed_texture_pvrtc','WEBKIT_WEBGL_compressed_texture_pvrtc'])?.COMPRESSED_RGB_PVRTC_2BPPV1_IMG;
            case 'pvrtc1-4-rgb': return getExtension(['WEBGL_compressed_texture_pvrtc','WEBKIT_WEBGL_compressed_texture_pvrtc'])?.COMPRESSED_RGB_PVRTC_4BPPV1_IMG;
            case 'pvrtc1-2-rgba': return getExtension(['WEBGL_compressed_texture_pvrtc','WEBKIT_WEBGL_compressed_texture_pvrtc'])?.COMPRESSED_RGBA_PVRTC_2BPPV1_IMG;
            case 'pvrtc1-4': return getExtension(['WEBGL_compressed_texture_pvrtc','WEBKIT_WEBGL_compressed_texture_pvrtc'])?.COMPRESSED_RGBA_PVRTC_4BPPV1_IMG;
            case 'etc1': return getExtension(['WEBGL_compressed_texture_etc1'])?.COMPRESSED_RGB_ETC1_WEBGL ??
                getExtension(['WEBGL_compressed_texture_etc'])?.COMPRESSED_RGB8_ETC2;
            case 'etc2-rgba': return getExtension(['WEBGL_compressed_texture_etc'])?.COMPRESSED_RGBA8_ETC2_EAC;
        }
    }

    function supportsAssetTexture(encoding) { return !!gl && !!assetPixelFormat(encoding); }

    function uploadAssetMip(id, encoding, level, levels, width, height, pointer, length) {
        const heap = getWasmHeapU8(), format = assetPixelFormat(encoding), start = pointer >>> 0;
        if (!format || !heap || start > heap.length - length) return false;
        let entry = textures.get(id);
        if (level === 0 && !entry) {
            const texture = gl.createTexture();
            if (!texture) return false;
            entry = {texture, width, height, framebuffer:null, storageKey:encoding};
            textures.set(id, entry);
        }
        if (!entry) return false;
        gl.bindTexture(gl.TEXTURE_2D,entry.texture);
        discardWebGLErrors();
        if (level === 0) {
            entry.storageKey = encoding;
            gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE);
            gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);
            gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.LINEAR);
            const complete = (1 << (levels - 1)) <= Math.max(width,height) && Math.max(width,height) >> (levels-1) === 1;
            const mipFilter = levels > 1 && (gl.TEXTURE_MAX_LEVEL !== undefined || complete && !(width & (width-1)) && !(height & (height-1)));
            entry.mipFilter = mipFilter;
            gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, mipFilter ? gl.LINEAR_MIPMAP_LINEAR : gl.LINEAR);
            if (gl.TEXTURE_MAX_LEVEL !== undefined) gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_MAX_LEVEL,levels-1);
            gl.pixelStorei(gl.UNPACK_ALIGNMENT,1);
            gl.pixelStorei(gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL,false);
        }
        const bytes = heap.subarray(start,start+length);
        if (encoding === 'rgba8888') gl.texImage2D(gl.TEXTURE_2D,level,gl.RGBA,width,height,0,gl.RGBA,gl.UNSIGNED_BYTE,bytes);
        else if (encoding === 'rgba4444' || encoding === 'rgba5551' || encoding === 'rgb565') {
            const layout = encoding === 'rgb565' ? gl.RGB : gl.RGBA;
            const words = bytes.byteOffset % 2 === 0 ? new Uint16Array(bytes.buffer,bytes.byteOffset,length/2) : new Uint16Array(bytes.slice().buffer);
            gl.texImage2D(gl.TEXTURE_2D,level,layout,width,height,0,layout,format,words);
        } else gl.compressedTexImage2D(gl.TEXTURE_2D,level,format,width,height,0,bytes);
        return checkTextureUploadError('[WindEngine/WebGL] Asset mip upload failed');
    }

    function uploadTextureFromWasm(id, width, height, format, pointer, byteLength, x, y, uploadWidth, uploadHeight) {
        if (!gl || byteLength <= 0) {
            return false;
        }

        const heap = getWasmHeapU8();
        if (!heap) {
            return false;
        }

        let start = Number(pointer);
        const length = Number(byteLength);
        if (!Number.isFinite(start) || !Number.isFinite(length) || length <= 0) {
            return false;
        }

        if (start < 0) {
            start = start >>> 0;
        }

        const end = start + length;
        if (start < 0 || end > heap.byteLength) {
            return false;
        }

        const data = heap.subarray(start, end);
        return ensureTexture(id, width, height, null, format, data, x, y, uploadWidth, uploadHeight) !== null;
    }

    function allocateTexture(id, width, height) {
        if (!gl || id <= 0 || width <= 0 || height <= 0) {
            return false;
        }

        return ensureTexture(id, width, height, null) !== null;
    }

    function allocateMultisampleTexture(id, width, height) {
        if (!gl?.renderbufferStorageMultisample || id <= 0 || width <= 0 || height <= 0 ||
            width > gl.getParameter(gl.MAX_RENDERBUFFER_SIZE) || height > gl.getParameter(gl.MAX_RENDERBUFFER_SIZE))
            return false;
        const samples = 4;
        if (!gl.getInternalformatParameter(gl.RENDERBUFFER, gl.RGBA8, gl.SAMPLES).includes(samples) ||
            !gl.getInternalformatParameter(gl.RENDERBUFFER, gl.DEPTH_COMPONENT16, gl.SAMPLES).includes(samples))
            return false;

        const entry = ensureTexture(id, width, height, null);
        if (!entry) return false;
        if (entry.multisample) return true;
        const framebuffer = gl.createFramebuffer();
        const color = gl.createRenderbuffer();
        const depth = gl.createRenderbuffer();
        try {
            if (!framebuffer || !color || !depth) return false;
            gl.bindFramebuffer(gl.FRAMEBUFFER, framebuffer);
            gl.bindRenderbuffer(gl.RENDERBUFFER, color);
            gl.renderbufferStorageMultisample(gl.RENDERBUFFER, samples, gl.RGBA8, width, height);
            gl.framebufferRenderbuffer(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.RENDERBUFFER, color);
            gl.bindRenderbuffer(gl.RENDERBUFFER, depth);
            gl.renderbufferStorageMultisample(gl.RENDERBUFFER, samples, gl.DEPTH_COMPONENT16, width, height);
            gl.framebufferRenderbuffer(gl.FRAMEBUFFER, gl.DEPTH_ATTACHMENT, gl.RENDERBUFFER, depth);
            if (gl.checkFramebufferStatus(gl.FRAMEBUFFER) !== gl.FRAMEBUFFER_COMPLETE) return false;
            gl.bindFramebuffer(gl.FRAMEBUFFER, ensureFramebuffer(entry));
            if (gl.checkFramebufferStatus(gl.FRAMEBUFFER) !== gl.FRAMEBUFFER_COMPLETE) return false;
            entry.multisample = { framebuffer, color, depth, depthInitialized: false };
            return true;
        } finally {
            gl.bindFramebuffer(gl.FRAMEBUFFER, null);
            gl.bindRenderbuffer(gl.RENDERBUFFER, null);
            if (!entry.multisample) {
                gl.deleteFramebuffer(framebuffer);
                gl.deleteRenderbuffer(color);
                gl.deleteRenderbuffer(depth);
                deleteTexture(id);
            }
        }
    }

    function resolveMultisampleTarget() {
        const entry = pendingResolve;
        if (!entry) return;
        gl.disable(gl.SCISSOR_TEST);
        gl.bindFramebuffer(gl.READ_FRAMEBUFFER, entry.multisample.framebuffer);
        gl.bindFramebuffer(gl.DRAW_FRAMEBUFFER, entry.framebuffer);
        gl.blitFramebuffer(0, 0, entry.width, entry.height, 0, 0, entry.width, entry.height, gl.COLOR_BUFFER_BIT, gl.NEAREST);
        pendingResolve = null;
    }

    function deleteTexture(id) {
        meshes?.dropDepth(id);
        if (!gl) {
            return;
        }

        const entry = textures.get(id);
        if (!entry) {
            return;
        }

        if (entry.framebuffer) {
            gl.deleteFramebuffer(entry.framebuffer);
        }

        if (entry.multisample) {
            if (pendingResolve === entry) pendingResolve = null;
            gl.deleteFramebuffer(entry.multisample.framebuffer);
            gl.deleteRenderbuffer(entry.multisample.color);
            gl.deleteRenderbuffer(entry.multisample.depth);
        }

        gl.deleteTexture(entry.texture);
        textures.delete(id);
    }

    function bindWasmTarget(id, width, height, attachments) {
        if (pendingResolve && pendingResolve !== textures.get(id)) resolveMultisampleTarget();
        if (id === 0) {
            gl.bindFramebuffer(gl.FRAMEBUFFER, null);
        } else {
            const entry = ensureTexture(id, width, height, null);
            if (!entry) {
                throw new Error(`[WindEngine/WebGL] Failed to allocate render target ${id} (${width}x${height}).`);
            }

            if (entry.multisample && attachments?.length)
                throw new Error('Multisampled scene targets require a single color attachment.');
            gl.bindFramebuffer(gl.FRAMEBUFFER, entry.multisample?.framebuffer || ensureFramebuffer(entry));
            if (entry.multisample) pendingResolve = entry;
            const count = 1 + (attachments?.length || 0);
            if (count > 1 || entry.colorCount > 1) {
                const buffers = [gl.COLOR_ATTACHMENT0];
                for (let slot = 1; slot < Math.max(count, entry.colorCount || 1); slot++) {
                    const attachment = slot < count ? textures.get(attachments[slot - 1]) : null;
                    if (slot < count && !attachment) throw new Error('Missing WebGL color attachment.');
                    gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0 + slot, gl.TEXTURE_2D, attachment?.texture || null, 0);
                    if (attachment) buffers.push(gl.COLOR_ATTACHMENT0 + slot);
                }
                if (gl.drawBuffers) gl.drawBuffers(buffers);
                else drawBuffersExtension.drawBuffersWEBGL(buffers);
                if (gl.checkFramebufferStatus(gl.FRAMEBUFFER) !== gl.FRAMEBUFFER_COMPLETE) throw new Error('Incomplete WebGL framebuffer.');
            }
            entry.colorCount = count;
        }

        gl.viewport(0, 0, width, height);
    }

    // WebGLUniformLocation 属于具体 program；WeakMap 不阻止已释放的 program 被回收。
    function uniformChanged(location, x, y, z, w) {
        if (location === null) return false;
        const previous = uniformValues.get(location);
        if (
            previous &&
            Object.is(previous[0], x) &&
            Object.is(previous[1], y) &&
            Object.is(previous[2], z) &&
            Object.is(previous[3], w)
        ) {
            return false;
        }
        if (previous) {
            previous[0] = x;
            previous[1] = y;
            previous[2] = z;
            previous[3] = w;
        } else {
            uniformValues.set(location, [x, y, z, w]);
        }
        return true;
    }

    function setUniform1i(location, x) {
        x |= 0;
        if (uniformChanged(location, x)) gl.uniform1i(location, x);
    }

    function setUniform1f(location, x) {
        x = Math.fround(x);
        if (uniformChanged(location, x)) gl.uniform1f(location, x);
    }

    function setUniform2f(location, x, y) {
        x = Math.fround(x);
        y = Math.fround(y);
        if (uniformChanged(location, x, y)) gl.uniform2f(location, x, y);
    }

    function setUniform3f(location, x, y, z) {
        x = Math.fround(x);
        y = Math.fround(y);
        z = Math.fround(z);
        if (uniformChanged(location, x, y, z)) gl.uniform3f(location, x, y, z);
    }

    function setUniform4f(location, x, y, z, w) {
        x = Math.fround(x);
        y = Math.fround(y);
        z = Math.fround(z);
        w = Math.fround(w);
        if (uniformChanged(location, x, y, z, w)) gl.uniform4f(location, x, y, z, w);
    }

    function configureWasmStandardProgram(targetWidth, targetHeight) {
        gl.useProgram(program);
        gl.bindBuffer(gl.ARRAY_BUFFER, vertexBuffer);
        setUniform2f(resolutionLocation, targetWidth, targetHeight);
        gl.enableVertexAttribArray(positionLocation);
        gl.enableVertexAttribArray(texCoordLocation);
        gl.enableVertexAttribArray(colorLocation);
        gl.vertexAttribPointer(positionLocation, 2, gl.FLOAT, false, WEBGL_VERTEX_STRIDE, 0);
        gl.vertexAttribPointer(texCoordLocation, 2, gl.FLOAT, false, WEBGL_VERTEX_STRIDE, 8);
        gl.vertexAttribPointer(colorLocation, 4, gl.UNSIGNED_BYTE, true, WEBGL_VERTEX_STRIDE, 16);
    }

    function configureWasmRenderEffectProgram(entry, commands, commandOffset) {
        gl.useProgram(entry.program);
        gl.bindBuffer(gl.ARRAY_BUFFER, vertexBuffer);
        for (const location of [0, 1, 2]) {
            gl.enableVertexAttribArray(location);
        }

        gl.vertexAttribPointer(0, 2, gl.FLOAT, false, WEBGL_VERTEX_STRIDE, 0);
        gl.vertexAttribPointer(1, 2, gl.FLOAT, false, WEBGL_VERTEX_STRIDE, 8);
        gl.vertexAttribPointer(2, 4, gl.UNSIGNED_BYTE, true, WEBGL_VERTEX_STRIDE, 16);
        if (entry.uniforms.length > 0) {
            const constantsOffset = commandOffset + 56;
            for (const uniform of entry.uniforms) {
                const offset = constantsOffset + uniform.offset * 4;
                switch (uniform.type) {
                    case 0:
                        setUniform1f(uniform.location, commands.getFloat32(offset, true));
                        break;
                    case 1:
                        setUniform1i(uniform.location, commands.getInt32(offset, true));
                        break;
                    case 2:
                        setUniform2f(
                            uniform.location,
                            commands.getFloat32(offset, true),
                            commands.getFloat32(offset + 4, true),
                        );
                        break;
                    case 3:
                        setUniform3f(
                            uniform.location,
                            commands.getFloat32(offset, true),
                            commands.getFloat32(offset + 4, true),
                            commands.getFloat32(offset + 8, true),
                        );
                        break;
                    case 4:
                        setUniform4f(
                            uniform.location,
                            commands.getFloat32(offset, true),
                            commands.getFloat32(offset + 4, true),
                            commands.getFloat32(offset + 8, true),
                            commands.getFloat32(offset + 12, true),
                        );
                        break;
                    case 5:
                        if (!uniform.matrixBits) {
                            uniform.matrixBits = new Uint32Array(16);
                            uniform.matrix = new Float32Array(16);
                        }
                        let changed = !uniform.matrixValid;
                        for (let component = 0; component < 16; component++) {
                            const bits = commands.getUint32(offset + component * 4, true);
                            changed ||= uniform.matrixBits[component] !== bits;
                            uniform.matrixBits[component] = bits;
                        }
                        if (!changed) break;
                        uniform.matrixValid = true;
                        const matrix = uniform.matrix;
                        for (let row = 0; row < 4; row++) {
                            for (let column = 0; column < 4; column++) {
                                matrix[column * 4 + row] = commands.getFloat32(offset + (row * 4 + column) * 4, true);
                            }
                        }
                        gl.uniformMatrix4fv(uniform.location, false, matrix);
                        break;
                }
            }
        } else if (renderEffectUniformBuffer) {
            const bytes = new Uint8Array(commands.buffer, commands.byteOffset + commandOffset + 56, 256);
            let changed = effectUniformBytes === null;
            if (!changed) {
                for (let i = 0; i < bytes.length; i++) {
                    if (effectUniformBytes[i] !== bytes[i]) {
                        changed = true;
                        break;
                    }
                }
            }
            if (changed) {
                effectUniformBytes ??= new Uint8Array(256);
                effectUniformBytes.set(bytes);
                gl.bindBuffer(gl.UNIFORM_BUFFER, renderEffectUniformBuffer);
                gl.bufferData(gl.UNIFORM_BUFFER, bytes, gl.DYNAMIC_DRAW);
                gl.bindBufferBase(gl.UNIFORM_BUFFER, 1, renderEffectUniformBuffer);
            }
        }
    }

    function applyWasmScissor(enabled, x, y, width, height, targetWidth, targetHeight) {
        gl.disable(gl.SCISSOR_TEST);
        if (enabled && !setScissor(x, y, width, height, targetWidth, targetHeight)) {
            return false;
        }

        return true;
    }

    function discardWebGLErrors() {
        for (let index = 0; index < 16 && gl.getError() !== gl.NO_ERROR; index++) {
            // Discard errors from unrelated earlier rendering before a synchronous transfer.
        }
    }

    function clearWebGL(targetId, targetWidth, targetHeight, x, y, width, height, red, green, blue, alpha) {
        if (!gl) {
            return;
        }

        bindWasmTarget(targetId, targetWidth, targetHeight);
        if (!applyWasmScissor(true, x, y, width, height, targetWidth, targetHeight)) {
            return;
        }

        gl.clearColor(red, green, blue, alpha);
        gl.clear(gl.COLOR_BUFFER_BIT);
        gl.disable(gl.SCISSOR_TEST);
    }

    function submitDrawsFromWasm(vertexPointer, vertexCount, commandPointer, commandCount) {
        if (!gl || vertexCount <= 0 || commandCount <= 0) {
            return;
        }

        const heap = getWasmHeapU8();
        if (!heap) {
            throw new Error('[WindEngine/WebGL] The WebAssembly heap is unavailable while submitting draws.');
        }

        let vertexStart = Number(vertexPointer);
        let commandStart = Number(commandPointer);
        if (vertexStart < 0) {
            vertexStart = vertexStart >>> 0;
        }

        if (commandStart < 0) {
            commandStart = commandStart >>> 0;
        }

        const vertexByteLength = Number(vertexCount) * WEBGL_VERTEX_STRIDE;
        const commandByteLength = Number(commandCount) * WEBGL_DRAW_COMMAND_SIZE;
        const vertexEnd = vertexStart + vertexByteLength;
        const commandEnd = commandStart + commandByteLength;
        if (
            !Number.isSafeInteger(vertexStart) ||
            !Number.isSafeInteger(commandStart) ||
            vertexStart < 0 ||
            commandStart < 0 ||
            vertexEnd > heap.byteLength ||
            commandEnd > heap.byteLength
        ) {
            throw new Error('[WindEngine/WebGL] A draw batch points outside the WebAssembly heap.');
        }

        gl.bindBuffer(gl.ARRAY_BUFFER, vertexBuffer);
        gl.bufferData(gl.ARRAY_BUFFER, heap.subarray(vertexStart, vertexEnd), gl.DYNAMIC_DRAW);
        const commands = new DataView(heap.buffer, heap.byteOffset + commandStart, commandByteLength);
        for (let index = 0; index < commandCount; index++) {
            const offset = index * WEBGL_DRAW_COMMAND_SIZE;
            const shaderType = commands.getInt32(offset, true);
            const primitiveType = commands.getInt32(offset + 4, true);
            const targetId = commands.getInt32(offset + 8, true);
            const targetWidth = commands.getInt32(offset + 12, true);
            const targetHeight = commands.getInt32(offset + 16, true);
            const textureId = commands.getInt32(offset + 20, true);
            const firstVertex = commands.getInt32(offset + 24, true);
            const drawVertexCount = commands.getInt32(offset + 28, true);
            const drawMode = commands.getInt32(offset + 32, true);
            const scissorEnabled = commands.getInt32(offset + 36, true) !== 0;
            const scissorX = commands.getInt32(offset + 40, true);
            const scissorY = commands.getInt32(offset + 44, true);
            const scissorWidth = commands.getInt32(offset + 48, true);
            const scissorHeight = commands.getInt32(offset + 52, true);
            if (firstVertex < 0 || drawVertexCount <= 0 || firstVertex + drawVertexCount > vertexCount) {
                throw new Error(`[WindEngine/WebGL] Draw command ${index} has an invalid vertex range.`);
            }

            let extraTargets;
            for (let slot = 1; slot < 8; slot++) {
                const extra = commands.getInt32(offset + 312 + 4 * slot, true);
                if (!extra) break;
                (extraTargets ??= []).push(extra);
            }
            bindWasmTarget(targetId, targetWidth, targetHeight, extraTargets);
            if (
                !applyWasmScissor(
                    scissorEnabled,
                    scissorX,
                    scissorY,
                    scissorWidth,
                    scissorHeight,
                    targetWidth,
                    targetHeight,
                )
            ) {
                continue;
            }

            setBlend(drawMode);
            gl.activeTexture(gl.TEXTURE0);
            const textureEntry = textureId === 0 ? null : textures.get(textureId);
            if (textureId !== 0 && !textureEntry) {
                throw new Error(`[WindEngine/WebGL] Draw command ${index} references missing texture ${textureId}.`);
            }

            if (shaderType === WEBGL_SHADER_STANDARD) {
                configureWasmStandardProgram(targetWidth, targetHeight);
                gl.bindTexture(gl.TEXTURE_2D, textureEntry?.texture || whiteTexture);
                setUniform1i(textureUniformLocation, 0);
                setUniform1f(useTextureUniformLocation, textureEntry ? 1.0 : 0.0);
            } else {
                const effectProgram = renderEffectPrograms.get(shaderType);
                if (!effectProgram) {
                    throw new Error(`[WindEngine/WebGL] Draw command ${index} uses unknown shader ${shaderType}.`);
                }

                configureWasmRenderEffectProgram(effectProgram, commands, offset);
                for (const { location, slot } of effectProgram.samplers.values()) {
                    const id = commands.getInt32(offset + 344 + 4 * slot, true) || (slot === 0 ? textureId : 0);
                    if (id && (id === targetId || extraTargets?.includes(id))) throw new Error('Cannot sample a WebGL render attachment.');
                    const resource = id ? textures.get(id) : null;
                    if (id && !resource) throw new Error('Missing WebGL effect texture.');
                    gl.activeTexture(gl.TEXTURE0 + slot);
                    gl.bindTexture(gl.TEXTURE_2D, resource?.texture || whiteTexture);
                    setUniform1i(location, slot);
                }
                gl.activeTexture(gl.TEXTURE0);
            }

            const primitive = primitiveType === WEBGL_PRIMITIVE_LINES ? gl.LINES : gl.TRIANGLES;
            gl.drawArrays(primitive, firstVertex, drawVertexCount);
        }

        gl.disable(gl.SCISSOR_TEST);
    }

    function readTextureFromWasm(id, width, height, pointer, byteLength) {
        if (!gl || id <= 0 || byteLength < width * height * 4) {
            return false;
        }

        const entry = textures.get(id);
        const heap = getWasmHeapU8();
        if (!entry || !heap || entry.width !== width || entry.height !== height) {
            return false;
        }

        let start = Number(pointer);
        if (start < 0) {
            start = start >>> 0;
        }

        const end = start + Number(byteLength);
        if (!Number.isSafeInteger(start) || start < 0 || end > heap.byteLength) {
            return false;
        }

        if (pendingResolve === entry) resolveMultisampleTarget();
        gl.bindFramebuffer(gl.FRAMEBUFFER, ensureFramebuffer(entry));
        discardWebGLErrors();
        gl.readPixels(0, 0, width, height, gl.RGBA, gl.UNSIGNED_BYTE, heap.subarray(start, start + width * height * 4));
        return checkTextureUploadError(`[WindEngine/WebGL] Failed to read texture ${id}`);
    }

    function flushWebGL() {
        if (gl) {
            resolveMultisampleTarget();
            gl.flush();
        }
    }

    function clearStage() {
        if (!canvas) {
            return;
        }

        if (!gl) {
            return;
        }

        gl.bindFramebuffer(gl.FRAMEBUFFER, null);
        gl.viewport(0, 0, canvas.width, canvas.height);
        gl.disable(gl.SCISSOR_TEST);
        gl.clearColor(0.12, 0.18, 0.13, 1.0);
        gl.clear(gl.COLOR_BUFFER_BIT);
    }

    function detachInputHandlers() {
        clearPointerInput();
        for (const removeListener of inputListenerRemovers) {
            removeListener();
        }

        inputListenerRemovers = [];
        plainEditor?.remove();
        passwordEditor?.remove();
        plainEditor = passwordEditor = textInputElement = null;
        keyboardOptions = {};
        if (imeElement) {
            imeElement.remove();
            imeElement = null;
        }
        textInputEnabled = false;
        reportedTextInputOcclusion = 0;
        textCompositionActive = false;
        pendingTextCompositionEnd = null;
        textInputState = null;
        textInputSession++;
        textInputPressedKeys.clear();
        clipboardPasteRequest = null;
        if (resizeObserver) {
            resizeObserver.disconnect();
            resizeObserver = null;
        }

        safeAreaProbe?.remove();
        safeAreaProbe = null;
        reportedSafeArea = [];

        if (resizeAnimationFrame) {
            window.cancelAnimationFrame(resizeAnimationFrame);
            resizeAnimationFrame = 0;
        }

        detachPixelRatioHandler();
    }

    function addInputListener(type, handler, options) {
        canvas.addEventListener(type, handler, options);
        inputListenerRemovers.push(() => canvas.removeEventListener(type, handler, options));
    }

    function addWindowInputListener(type, handler, options) {
        window.addEventListener(type, handler, options);
        inputListenerRemovers.push(() => window.removeEventListener(type, handler, options));
    }

    function addDocumentInputListener(type, handler, options) {
        document.addEventListener(type, handler, options);
        inputListenerRemovers.push(() => document.removeEventListener(type, handler, options));
    }

    function addTextInputListener(type, handler, options) {
        for (const element of [plainEditor, passwordEditor]) {
            const dispatch = event => {
                if (textInputElement === element && textInputEnabled) handler(event);
            };
            element.addEventListener(type, dispatch, options);
            inputListenerRemovers.push(() => element.removeEventListener(type, dispatch, options));
        }
    }

    function addImeListener(type, handler, options) {
        const dispatch = event => {
            if (!keyboardOptions.secure) handler(event);
        };
        imeElement.addEventListener(type, dispatch, options);
        inputListenerRemovers.push(() => imeElement?.removeEventListener(type, dispatch, options));
    }

    function getFullScreenElement() {
        return (
            document.fullscreenElement ||
            document.webkitFullscreenElement ||
            document.mozFullScreenElement ||
            document.msFullscreenElement ||
            null
        );
    }

    function isStageFullScreen() {
        return getFullScreenElement() === stage;
    }

    function getFullScreenRequest(target) {
        return (
            target.requestFullscreen ||
            target.webkitRequestFullscreen ||
            target.mozRequestFullScreen ||
            target.msRequestFullscreen ||
            null
        );
    }

    function getFullScreenExit() {
        return (
            document.exitFullscreen ||
            document.webkitExitFullscreen ||
            document.mozCancelFullScreen ||
            document.msExitFullscreen ||
            null
        );
    }

    function notifyFullScreenState() {
        if (inputHost) {
            inputHost.invokeMethodAsync('UpdateFullScreenState', isStageFullScreen()).catch(() => {});
        }
    }

    function finishFullScreenRequest() {
        fullScreenRequestInFlight = false;
        notifyFullScreenState();
        requestFullScreenSurfaceRefresh();
    }

    function tryApplyFullScreenRequest() {
        if (!stage) {
            return false;
        }

        if (desiredFullScreen === isStageFullScreen()) {
            pendingFullScreenRequest = false;
            notifyFullScreenState();
            return true;
        }

        if (fullScreenRequestInFlight) {
            pendingFullScreenRequest = true;
            return true;
        }

        try {
            let operation = null;
            if (desiredFullScreen) {
                const request = getFullScreenRequest(stage);
                if (!request) {
                    pendingFullScreenRequest = false;
                    notifyFullScreenState();
                    return false;
                }

                operation = request.call(stage);
            } else {
                const exit = getFullScreenExit();
                if (!getFullScreenElement() || !exit) {
                    pendingFullScreenRequest = false;
                    notifyFullScreenState();
                    return true;
                }

                operation = exit.call(document);
            }

            fullScreenRequestInFlight = true;
            Promise.resolve(operation)
                .then(() => {
                    pendingFullScreenRequest = false;
                })
                .catch((error) => {
                    pendingFullScreenRequest = desiredFullScreen && !isStageFullScreen();
                    console.warn('[WindEngine/Web] Fullscreen request failed.', error);
                })
                .finally(finishFullScreenRequest);
            return true;
        } catch (error) {
            pendingFullScreenRequest = desiredFullScreen && !isStageFullScreen();
            console.warn('[WindEngine/Web] Fullscreen request failed.', error);
            notifyFullScreenState();
            return false;
        }
    }

    function setFullScreen(enabled) {
        desiredFullScreen = enabled === true;
        tryApplyFullScreenRequest();
        return desiredFullScreen;
    }

    function retryPendingFullScreenRequest() {
        if (pendingFullScreenRequest && desiredFullScreen && !isStageFullScreen()) {
            tryApplyFullScreenRequest();
        }
    }

    function isPhoneDevice() {
        if (navigator.userAgentData && typeof navigator.userAgentData.mobile === 'boolean') {
            return navigator.userAgentData.mobile;
        }

        const userAgent = navigator.userAgent || '';
        if (/Android|iPhone|iPod|Mobile|Windows Phone/i.test(userAgent)) {
            return true;
        }

        return (
            (navigator.maxTouchPoints || 0) > 1 &&
            window.matchMedia('(pointer: coarse)').matches &&
            !window.matchMedia('(hover: hover)').matches
        );
    }

    function getPreferredLanguage(fallback = 'en') {
        const languages = [...(navigator.languages ?? []), navigator.language, navigator.userLanguage];
        const language = languages.find((value) => typeof value === 'string' && value.trim().length > 0);
        return language?.trim() ?? fallback;
    }

    function setDocumentLanguage(language) {
        document.documentElement.lang = language || 'en';
    }

    function clamp(value, min, max) {
        return Math.min(Math.max(value, min), max);
    }

    function getDevicePixelRatio() {
        const pixelRatio = Number(window.devicePixelRatio);
        return Number.isFinite(pixelRatio) && pixelRatio > 1 ? pixelRatio : 1;
    }

    function mapPointer(event) {
        const rect = canvas.getBoundingClientRect();
        const cssWidth = rect.width || canvas.clientWidth || canvas.width || 1;
        const cssHeight = rect.height || canvas.clientHeight || canvas.height || 1;
        return {
            x: ((event.clientX - rect.left) * canvas.width) / cssWidth,
            y: ((event.clientY - rect.top) * canvas.height) / cssHeight,
        };
    }

    function buttonsFromPointerEvent(event) {
        let buttons = event.buttons || 0;
        if (buttons === 0 && event.type === 'pointerdown') {
            buttons =
                event.button === 0 ? 1 : event.button === 2 ? 2 : event.button === 1 ? 4 : event.button >= 3 && event.button <= 5 ? 1 << event.button : 0;
        }

        return buttons;
    }

    function sendPointerInput(event, buttonsOverride, wheelDelta, horizontalDelta = 0) {
        if (!inputHost || !canvas) {
            return;
        }

        if (touchPointers.size > 0) {
            clearPointerInput();
        }
        touchInputMode = false;
        const point = mapPointer(event);
        pointerButtons = buttonsOverride;
        inputHost
            .invokeMethodAsync(
                'UpdateMouseButtons',
                point.x,
                point.y,
                pointerButtons,
                Math.trunc(wheelDelta || 0),
                horizontalDelta,
            )
            .catch(() => {});
    }

    function sendTouchInput(event, phase) {
        if (!inputHost || !canvas) return;
        const point = mapPointer(event);
        inputHost.invokeMethodAsync('UpdateTouchInput', event.pointerId, point.x, point.y, phase).catch(() => {});
    }

    function releasePointerCapture(pointerId) {
        try {
            canvas?.releasePointerCapture(pointerId);
        } catch {}
    }

    function calculateSurfaceSize() {
        const target = stage || canvas?.parentElement || canvas;
        if (!target) {
            return {
                width: surfaceWidth,
                height: surfaceHeight,
                cssWidth: surfaceCssWidth,
                cssHeight: surfaceCssHeight,
                pixelRatio: surfacePixelRatio,
            };
        }

        let width;
        let height;
        if (isStageFullScreen()) {
            const viewport = window.visualViewport;
            width = Math.max(
                document.documentElement.clientWidth || 0,
                window.innerWidth || 0,
                viewport ? viewport.width : 0,
            );
            height = Math.max(
                document.documentElement.clientHeight || 0,
                window.innerHeight || 0,
                viewport ? viewport.height : 0,
            );
        } else {
            const rect = target.getBoundingClientRect();
            const style = window.getComputedStyle(target);
            const paddingX = Number.parseFloat(style.paddingLeft) + Number.parseFloat(style.paddingRight);
            const paddingY = Number.parseFloat(style.paddingTop) + Number.parseFloat(style.paddingBottom);
            width = rect.width - paddingX;
            height = rect.height - paddingY;
        }

        const maxTextureSize = gl ? gl.getParameter(gl.MAX_TEXTURE_SIZE) : MAX_SURFACE_DIMENSION;
        const maxSurfaceDimension = Math.min(MAX_SURFACE_DIMENSION, maxTextureSize);
        const cssWidth = Math.trunc(clamp(width, MIN_SURFACE_WIDTH, maxSurfaceDimension));
        const cssHeight = Math.trunc(clamp(height, MIN_SURFACE_HEIGHT, maxSurfaceDimension));

        const requestedPixelRatio = getDevicePixelRatio();
        // 游戏逻辑画布为 800×600。低 DPI 小屏仍保留这个绘制分辨率，
        // 仅通过 CSS 缩小显示，避免物理像素裁剪范围截断逻辑坐标中的内容。
        const pixelRatio = Math.min(
            Math.max(requestedPixelRatio, 800 / cssWidth, 600 / cssHeight),
            maxSurfaceDimension / cssWidth,
            maxSurfaceDimension / cssHeight,
        );
        return {
            width: Math.round(cssWidth * pixelRatio),
            height: Math.round(cssHeight * pixelRatio),
            cssWidth,
            cssHeight,
            pixelRatio,
        };
    }

    function applySurfaceSize(size) {
        if (!canvas) {
            return;
        }

        surfaceWidth = size.width;
        surfaceHeight = size.height;
        surfaceCssWidth = size.cssWidth;
        surfaceCssHeight = size.cssHeight;
        surfacePixelRatio = size.pixelRatio;
        canvas.style.width = `${size.cssWidth}px`;
        canvas.style.height = `${size.cssHeight}px`;
        if (canvas.width !== size.width) {
            canvas.width = size.width;
        }

        if (canvas.height !== size.height) {
            canvas.height = size.height;
        }

        clearStage();
    }

    function getSurfaceSafeArea(size) {
        if (!safeAreaProbe) return [0, 0, 0, 0];
        const style = window.getComputedStyle(safeAreaProbe);
        const left = Number.parseFloat(style.paddingLeft);
        const top = Number.parseFloat(style.paddingTop);
        const right = Number.parseFloat(style.paddingRight);
        const bottom = Number.parseFloat(style.paddingBottom);
        const rect = canvas.getBoundingClientRect();
        if (rect.width <= 0 || rect.height <= 0) return [0, 0, 0, 0];
        const scaleX = size.width / rect.width;
        const scaleY = size.height / rect.height;
        return [
            left > 0 ? clamp(left - rect.left, 0, rect.width) * scaleX : 0,
            top > 0 ? clamp(top - rect.top, 0, rect.height) * scaleY : 0,
            right > 0 ? clamp(rect.right - (window.innerWidth - right), 0, rect.width) * scaleX : 0,
            bottom > 0 ? clamp(rect.bottom - (window.innerHeight - bottom), 0, rect.height) * scaleY : 0,
        ];
    }

    function isSurfaceSizeCurrent(size) {
        return (
            size.width === surfaceWidth &&
            size.height === surfaceHeight &&
            size.cssWidth === surfaceCssWidth &&
            size.cssHeight === surfaceCssHeight &&
            canvas.width === size.width &&
            canvas.height === size.height
        );
    }

    function synchronizeSurfaceSize() {
        if (resizeAnimationFrame) {
            window.cancelAnimationFrame(resizeAnimationFrame);
            resizeAnimationFrame = 0;
        }

        forceNextResizeNotification = false;
        const size = calculateSurfaceSize();
        if (!isSurfaceSizeCurrent(size)) {
            applySurfaceSize(size);
        }

        return size;
    }

    let reportedTextInputOcclusion = 0;
    function measureTextInputOcclusion() {
        const viewport = window.visualViewport;
        let occlusion = 0;
        if (textInputEnabled) {
            const rect = canvas.getBoundingClientRect();
            const keyboard = navigator.virtualKeyboard?.boundingRect;
            // innerHeight includes horizontal scrollbars, unlike the visual viewport.
            const layoutHeight = document.documentElement.clientHeight || window.innerHeight;
            let keyboardTop = rect.bottom;
            if (keyboard?.height > 0) {
                if (keyboard.left < rect.right && keyboard.right > rect.left && keyboard.bottom > rect.top)
                    keyboardTop = keyboard.top;
            } else if (viewport && ('ontouchstart' in window || navigator.maxTouchPoints > 0) &&
                Math.abs(viewport.scale - 1) < 0.01 && viewport.height < layoutHeight - 1) {
                // With a resized layout viewport the canvas already fits. Only count the covered part.
                keyboardTop = viewport.offsetTop + viewport.height;
            }
            if (rect.height > 0) occlusion = Math.round(clamp(rect.bottom - keyboardTop, 0, rect.height) * surfaceHeight / rect.height);
        }
        return occlusion;
    }

    function reportTextInputOcclusion() {
        const occlusion = measureTextInputOcclusion();
        if (reportedTextInputOcclusion === occlusion || !inputHost) return;
        reportedTextInputOcclusion = occlusion;
        inputHost.invokeMethodAsync('UpdateTextInputOcclusion', occlusion).catch(() => {});
    }

    function refreshSurfaceSize() {
        resizeAnimationFrame = 0;
        const forceNotify = forceNextResizeNotification;
        forceNextResizeNotification = false;
        const size = calculateSurfaceSize();
        const sizeChanged = !isSurfaceSizeCurrent(size);
        if (sizeChanged) applySurfaceSize(size);
        if (inputHost) {
            const safeArea = getSurfaceSafeArea(size);
            if (sizeChanged || forceNotify || safeArea.some((value, index) => value !== reportedSafeArea[index])) {
                reportedSafeArea = safeArea;
                inputHost.invokeMethodAsync('UpdateSurfaceMetrics', size.width, size.height, ...safeArea).catch(() => {});
            }
            reportTextInputOcclusion();
        }
    }

    function requestSurfaceSizeRefresh(forceNotify) {
        forceNextResizeNotification = forceNextResizeNotification || forceNotify === true;
        if (resizeAnimationFrame) {
            window.cancelAnimationFrame(resizeAnimationFrame);
        }

        resizeAnimationFrame = window.requestAnimationFrame(refreshSurfaceSize);
    }

    function requestFullScreenSurfaceRefresh() {
        requestSurfaceSizeRefresh(true);
        window.setTimeout(() => requestSurfaceSizeRefresh(true), 50);
        window.setTimeout(() => requestSurfaceSizeRefresh(true), 250);
    }

    function detachPixelRatioHandler() {
        if (!pixelRatioMediaQuery || !pixelRatioMediaQueryListener) {
            pixelRatioMediaQuery = null;
            pixelRatioMediaQueryListener = null;
            return;
        }

        if (typeof pixelRatioMediaQuery.removeEventListener === 'function') {
            pixelRatioMediaQuery.removeEventListener('change', pixelRatioMediaQueryListener);
        } else if (typeof pixelRatioMediaQuery.removeListener === 'function') {
            pixelRatioMediaQuery.removeListener(pixelRatioMediaQueryListener);
        }

        pixelRatioMediaQuery = null;
        pixelRatioMediaQueryListener = null;
    }

    function attachPixelRatioHandler() {
        detachPixelRatioHandler();
        if (typeof window.matchMedia !== 'function') {
            return;
        }

        pixelRatioMediaQuery = window.matchMedia(`(resolution: ${getDevicePixelRatio()}dppx)`);
        pixelRatioMediaQueryListener = () => {
            attachPixelRatioHandler();
            requestSurfaceSizeRefresh();
        };
        if (typeof pixelRatioMediaQuery.addEventListener === 'function') {
            pixelRatioMediaQuery.addEventListener('change', pixelRatioMediaQueryListener);
        } else if (typeof pixelRatioMediaQuery.addListener === 'function') {
            pixelRatioMediaQuery.addListener(pixelRatioMediaQueryListener);
        }
    }

    function attachResizeHandlers() {
        if (!canvas) {
            return;
        }

        safeAreaProbe = document.createElement('div');
        safeAreaProbe.style.cssText = 'position:fixed;top:0;left:0;width:0;height:0;box-sizing:content-box;visibility:hidden;pointer-events:none;' +
            'padding:' + ['top', 'right', 'bottom', 'left'].map(side =>
                `var(--wind-safe-area-${side}, env(safe-area-inset-${side}, 0px))`).join(' ');
        (stage || document.body).appendChild(safeAreaProbe);

        if (window.ResizeObserver) {
            resizeObserver = new ResizeObserver(requestSurfaceSizeRefresh);
            resizeObserver.observe(stage || canvas.parentElement || canvas);
            resizeObserver.observe(safeAreaProbe, { box: 'border-box' });
        }

        addWindowInputListener('resize', requestSurfaceSizeRefresh);
        const keyboard = navigator.virtualKeyboard;
        if (keyboard?.addEventListener) {
            keyboard.addEventListener('geometrychange', requestSurfaceSizeRefresh);
            inputListenerRemovers.push(() => keyboard.removeEventListener('geometrychange', requestSurfaceSizeRefresh));
        }
        const visualViewport = window.visualViewport;
        if (visualViewport) {
            for (const event of ['resize', 'scroll']) {
                visualViewport.addEventListener(event, requestSurfaceSizeRefresh);
                inputListenerRemovers.push(() => visualViewport.removeEventListener(event, requestSurfaceSizeRefresh));
            }
        }
        attachPixelRatioHandler();
        requestSurfaceSizeRefresh(true);
    }

    function attachFullScreenHandlers() {
        addDocumentInputListener('fullscreenchange', () => {
            pendingFullScreenRequest = false;
            desiredFullScreen = isStageFullScreen();
            notifyFullScreenState();
            requestFullScreenSurfaceRefresh();
        });
        addDocumentInputListener('webkitfullscreenchange', () => {
            pendingFullScreenRequest = false;
            desiredFullScreen = isStageFullScreen();
            notifyFullScreenState();
            requestFullScreenSurfaceRefresh();
        });
        addDocumentInputListener('fullscreenerror', () => {
            pendingFullScreenRequest = desiredFullScreen && !isStageFullScreen();
            notifyFullScreenState();
        });
        addDocumentInputListener('webkitfullscreenerror', () => {
            pendingFullScreenRequest = desiredFullScreen && !isStageFullScreen();
            notifyFullScreenState();
        });
    }

    function isAndroidChromiumBrowser() {
        const userAgent = navigator.userAgent || '';
        const userAgentData = navigator.userAgentData;
        const isAndroid = userAgentData?.platform === 'Android' || /Android/i.test(userAgent);
        if (!isAndroid) {
            return false;
        }

        if (
            Array.isArray(userAgentData?.brands) &&
            userAgentData.brands.some((brand) => /Chromium|Google Chrome|Microsoft Edge/i.test(brand.brand || ''))
        ) {
            return true;
        }

        return /(?:Chrome|Chromium|EdgA|OPR|SamsungBrowser)\//i.test(userAgent);
    }

    function isVibrationSupported() {
        return typeof navigator.vibrate === 'function' && isAndroidChromiumBrowser();
    }

    const vibrationHost = {
        isSupported: () => isVibrationSupported(),
        vibrate: (milliseconds) => {
            if (!isVibrationSupported()) {
                return false;
            }

            return navigator.vibrate(Math.trunc(clamp(milliseconds || 0, 1, 5000))) === true;
        },
    };

    const audioHost = (() => {
        const SAMPLE_RATE = 44100;
        const CHANNELS = 2;
        const PROCESSOR_BUFFER_SIZE = 2048;
        const MAX_QUEUE_FRAMES = SAMPLE_RATE;

        let context = null;
        let processor = null;
        let workletNode = null;
        let workletInitialization = null;
        let queue = [];
        let queuedFrames = 0;

        function ensureContext() {
            if (context) {
                return;
            }

            const AudioContextConstructor = window.AudioContext || window.webkitAudioContext;
            if (!AudioContextConstructor) {
                throw new Error('WebAudio is not available in this browser.');
            }

            context = new AudioContextConstructor({ sampleRate: SAMPLE_RATE });
            if (context.audioWorklet && typeof AudioWorkletNode === 'function') {
                workletInitialization = context.audioWorklet
                    .addModule(new URL('./wind-audio-worklet.js', import.meta.url))
                    .then(() => {
                        if (!context) {
                            return;
                        }

                        workletNode = new AudioWorkletNode(context, 'wind-pcm-output', {
                            numberOfInputs: 0,
                            numberOfOutputs: 1,
                            outputChannelCount: [CHANNELS],
                            processorOptions: {
                                channels: CHANNELS,
                                maxQueueFrames: MAX_QUEUE_FRAMES,
                            },
                        });
                        workletNode.port.onmessage = (event) => {
                            if (event.data?.type === 'consumed') {
                                queuedFrames = Math.max(
                                    0,
                                    queuedFrames - Math.max(0, Math.trunc(event.data.frameCount || 0)),
                                );
                            }
                        };
                        workletNode.connect(context.destination);
                        sendQueuedToWorklet();
                    })
                    .catch((error) => {
                        console.error('AudioWorklet initialization failed; using ScriptProcessor fallback.', error);
                        createFallbackProcessor();
                    });
                return;
            }

            createFallbackProcessor();
        }

        function createFallbackProcessor() {
            if (!context || processor || workletNode) {
                return;
            }

            processor = context.createScriptProcessor(PROCESSOR_BUFFER_SIZE, 0, CHANNELS);
            processor.onaudioprocess = processAudio;
            processor.connect(context.destination);
        }

        function sendQueuedToWorklet() {
            if (!workletNode) {
                return;
            }

            for (const item of queue) {
                const remainingSamples = item.offset === 0 ? item.samples : item.samples.slice(item.offset);
                const frameCount = Math.floor(remainingSamples.length / CHANNELS);
                workletNode.port.postMessage(
                    {
                        type: 'queue',
                        samples: remainingSamples.buffer,
                        frameCount,
                    },
                    [remainingSamples.buffer],
                );
            }

            queue = [];
        }

        function processAudio(event) {
            const leftOutput = event.outputBuffer.getChannelData(0);
            const rightOutput = event.outputBuffer.getChannelData(1);
            for (let i = 0; i < leftOutput.length; i++) {
                if (queue.length === 0) {
                    leftOutput[i] = 0;
                    rightOutput[i] = 0;
                    continue;
                }

                const item = queue[0];
                leftOutput[i] = item.samples[item.offset++] / 32768;
                rightOutput[i] = item.samples[item.offset++] / 32768;
                queuedFrames = Math.max(0, queuedFrames - 1);
                if (item.offset >= item.samples.length) {
                    queue.shift();
                }
            }
        }

        function readPcmSamples(bytes, frameCount) {
            const data = toByteArray(bytes);
            if (!data || data.byteLength < 2) {
                return new Int16Array(0);
            }

            const available = Math.floor(data.byteLength / (2 * CHANNELS));
            const frames = Math.min(available, Math.max(0, Math.trunc(frameCount ?? available)));
            const sampleCount = frames * CHANNELS;
            const samples = new Int16Array(sampleCount);
            for (let i = 0, j = 0; i < sampleCount; i++, j += 2) {
                const value = data[j] | (data[j + 1] << 8);
                samples[i] = (value << 16) >> 16;
            }

            return samples;
        }

        function dropQueuedFrames(frameCount) {
            let framesToDrop = Math.max(0, frameCount);
            while (framesToDrop > 0 && queue.length > 0) {
                const item = queue[0];
                const remainingFrames = Math.floor((item.samples.length - item.offset) / CHANNELS);
                const droppedFrames = Math.min(framesToDrop, remainingFrames);
                item.offset += droppedFrames * CHANNELS;
                queuedFrames = Math.max(0, queuedFrames - droppedFrames);
                framesToDrop -= droppedFrames;
                if (item.offset >= item.samples.length) {
                    queue.shift();
                }
            }
        }

        const outputs = new Map();

        function stopOutput(id) {
            const output = outputs.get(id);
            if (!output) return;
            outputs.delete(id);
            output.gain.disconnect();
            for (const source of output.sources) source.stop();
        }

        function getOutputTime(id, volume) {
            if (!(window.AudioContext || window.webkitAudioContext) || navigator.userActivation?.hasBeenActive === false) return -1;
            ensureContext();
            if (context.state !== 'running') {
                stopOutput(id);
                return -1;
            }
            let output = outputs.get(id);
            if (!output) {
                const gain = context.createGain();
                gain.connect(context.destination);
                output = { gain, origin: context.currentTime, sources: new Set() };
                outputs.set(id, output);
            }
            output.gain.gain.value = volume;
            return context.currentTime - output.origin;
        }

        function schedulePcm(id, seconds, bytes, frames) {
            const output = outputs.get(id);
            if (!output || frames <= 0) return;
            const data = toByteArray(bytes);
            const samples = new Float32Array(data.buffer, data.byteOffset, frames * CHANNELS);
            const buffer = context.createBuffer(CHANNELS, frames, SAMPLE_RATE);
            for (let c = 0; c < CHANNELS; c++) {
                const channel = buffer.getChannelData(c);
                for (let i = 0; i < frames; i++) channel[i] = samples[i * CHANNELS + c];
            }
            const start = output.origin + seconds;
            const late = Math.max(0, context.currentTime - start);
            if (late >= frames / SAMPLE_RATE) return;
            const source = context.createBufferSource();
            source.buffer = buffer;
            source.connect(output.gain);
            source.onended = () => output.sources.delete(source);
            output.sources.add(source);
            source.start(start + late, late);
        }

        function queuePcm(bytes, frameCount) {
            if (!(window.AudioContext || window.webkitAudioContext) || navigator.userActivation?.hasBeenActive === false) return -1;
            ensureContext();
            if (context.state !== 'running') {
                context.resume().catch((error) => {
                    console.error(error);
                });
            }

            const samples = readPcmSamples(bytes, frameCount);
            const frames = samples.length / CHANNELS;
            if (frames <= 0) {
                return queuedFrames;
            }

            queue.push({ samples, offset: 0 });
            queuedFrames += frames;
            if (!workletNode && queuedFrames > MAX_QUEUE_FRAMES) {
                dropQueuedFrames(queuedFrames - MAX_QUEUE_FRAMES);
            }
            sendQueuedToWorklet();
            return queuedFrames;
        }

        function unlock() {
            try {
                ensureContext();
                if (context.state !== 'running') {
                    context.resume().catch((error) => {
                        console.error(error);
                    });
                }
            } catch (error) {
                console.error(error);
            }
        }

        function flush() {
            for (const id of outputs.keys()) stopOutput(id);
            queue = [];
            queuedFrames = 0;
            workletNode?.port.postMessage({ type: 'flush' });
        }

        function dispose() {
            flush();
            if (workletNode) {
                workletNode.port.onmessage = null;
                workletNode.disconnect();
                workletNode = null;
            }

            workletInitialization = null;
            if (processor) {
                processor.disconnect();
                processor.onaudioprocess = null;
                processor = null;
            }

            if (context) {
                context.close().catch(() => {});
                context = null;
            }
        }

        return {
            unlock,
            queuePcm,
            getOutputTime,
            schedulePcm,
            stopOutput,
            flush,
            dispose,
            getState: () => context?.state ?? 'uninitialized',
            getQueuedFrames: () => queuedFrames,
        };
    })();

    function mapKeyboardEvent(event) {
        const code = event.code || '';
        if (code.length === 4 && code.startsWith('Key')) {
            return code.charCodeAt(3);
        }

        if (code.length === 6 && code.startsWith('Digit')) {
            return code.charCodeAt(5);
        }

        if (code.length === 7 && code.startsWith('Numpad')) {
            const digit = code.charCodeAt(6);
            if (digit >= 48 && digit <= 57) {
                return 96 + digit - 48;
            }
        }

        if (code.length >= 2 && code.startsWith('F')) {
            const functionKey = Number.parseInt(code.substring(1), 10);
            if (functionKey >= 1 && functionKey <= 12) {
                return 111 + functionKey;
            }
        }

        if (Object.hasOwn(KEY_CODE_ALIASES, code)) {
            return KEY_CODE_ALIASES[code];
        }

        const key = event.key || '';
        if (key.length === 1) {
            const upper = key.toUpperCase();
            const charCode = upper.charCodeAt(0);
            if ((charCode >= 48 && charCode <= 57) || (charCode >= 65 && charCode <= 90)) {
                return charCode;
            }
        }

        if (Object.hasOwn(KEY_CODE_ALIASES, key)) {
            return KEY_CODE_ALIASES[key];
        }

        return KEY_CODE_UNKNOWN;
    }

    function isTextInputKey(event) {
        if (event.ctrlKey || event.altKey || event.metaKey || event.isComposing) {
            return false;
        }

        return typeof event.key === 'string' && event.key.length === 1;
    }

    function sendKeyboardInput(event, pressed, textEditing = false) {
        if (!inputHost) {
            return;
        }

        const keyCode = mapKeyboardEvent(event);
        if (pressed && !['Alt', 'Control', 'Meta', 'Shift'].includes(event.key)) {
            clipboardPasteRequest = null;
        }
        if (keyCode !== KEY_CODE_UNKNOWN) {
            inputHost.invokeMethodAsync('UpdateKeyboardInput', keyCode, pressed).catch(() => {});
            if (!textEditing) {
                event.preventDefault();
            }
        }

        if (!textEditing && pressed && isTextInputKey(event)) {
            inputHost.invokeMethodAsync('DispatchTextInput', event.key).catch(() => {});
        }
    }

    function handleTextCommandShortcut(event) {
        if (
            !inputHost ||
            event.isComposing ||
            textCompositionActive ||
            event.keyCode === 229 ||
            event.altKey ||
            !(event.ctrlKey || event.metaKey)
        ) {
            return false;
        }

        const shortcut = String(event.key || '').toLowerCase();
        if (shortcut === 'a' || shortcut === 'c' || shortcut === 'x' || (textInputState && (shortcut === 'z' || shortcut === 'y'))) {
            clipboardPasteRequest = null;
            event.preventDefault();
            inputHost
                .invokeMethodAsync('DispatchTextInputShortcut', (shortcut === 'z' && event.shiftKey ? 'Y' : shortcut.toUpperCase()).charCodeAt(0))
                .catch(() => {});
            return true;
        }

        if (shortcut === 'v') {
            requestClipboardPaste();
            return true;
        }

        return false;
    }

    function beginClipboardPaste() {
        return (clipboardPasteRequest = { host: inputHost, selection: textInputState, handled: false });
    }

    function dispatchClipboardPaste(request, text) {
        if (!request.host || request.host !== inputHost || clipboardPasteRequest !== request || request.handled) {
            return;
        }

        request.handled = true;
        const selection = request.selection;
        request.host.invokeMethodAsync('DispatchClipboardPaste',
            text ?? '', selection?.text ?? '', selection?.anchor ?? 0, selection?.caret ?? 0, selection !== null).catch(() => {});
    }

    function requestClipboardPaste() {
        const request = beginClipboardPaste();
        if (!request.host || !navigator.clipboard?.readText) {
            return;
        }

        navigator.clipboard
            .readText()
            .then((text) => window.setTimeout(() => dispatchClipboardPaste(request, text), 0))
            .catch(() => {});
    }

    function normalizeTextInputState(state) {
        const text = valueOf(state, 'text', 'Text', '');
        const anchor = normalizeUtf16Index(text, valueOf(state, 'selectionAnchor', 'SelectionAnchor', text.length));
        const caret = normalizeUtf16Index(text, valueOf(state, 'selectionCaret', 'SelectionCaret', anchor));
        return { raw: state, text, anchor, caret, multiline: valueOf(state, 'multiline', 'Multiline', false) };
    }

    function updateTextInputState(next) {
        if (textInputState?.text !== next?.text || textInputState?.anchor !== next?.anchor ||
            textInputState?.caret !== next?.caret || textInputState?.multiline !== next?.multiline) {
            clipboardPasteRequest = null;
        }
        textInputState = next;
    }

    function normalizeUtf16Index(text, index) {
        let normalized = Math.max(0, Math.min(text.length, Number(index) || 0));
        if (normalized > 0 && normalized < text.length) {
            const previous = text.charCodeAt(normalized - 1);
            const current = text.charCodeAt(normalized);
            if (previous >= 0xd800 && previous <= 0xdbff && current >= 0xdc00 && current <= 0xdfff) {
                normalized--;
            }
        }

        return normalized;
    }

    function applyStateToTextInputElement() {
        if (!textInputElement || !textInputState) {
            return;
        }

        // Password inputs strip line endings. Preserve offsets in multiline documents.
        const value = nativeInputValue();
        if (textInputElement.value !== value) textInputElement.value = value;
        const start = Math.min(textInputState.anchor, textInputState.caret);
        const end = Math.max(textInputState.anchor, textInputState.caret);
        const direction = textInputState.anchor > textInputState.caret ? 'backward' : 'forward';
        if (textInputElement.selectionStart !== start || textInputElement.selectionEnd !== end ||
            (start !== end && textInputElement.selectionDirection !== direction)) {
            textInputElement.setSelectionRange(start, end, direction);
        }
    }

    function nativeInputValue() {
        return keyboardOptions.secure ? textInputState.text.replace(/\n/g, ' ') : textInputState.text;
    }

    function configureKeyboard(state) {
        const { secure, inputMode, enterKeyHint, autoCapitalize, autoCorrect, suggestions } = state;
        keyboardOptions = { secure, submitOnEnter: state.submitOnEnter };
        textInputElement.inputMode = inputMode || 'text';
        textInputElement.enterKeyHint = enterKeyHint || (state.multiline ? 'enter' : 'done');
        const hint = (name, option, enabled, disabled) => {
            if (!secure && (option == null || option < 0)) textInputElement.removeAttribute?.(name);
            else textInputElement.setAttribute(name, !secure && option ? enabled : disabled);
        };
        hint('autocorrect', autoCorrect, 'on', 'off');
        hint('autocapitalize', autoCapitalize, 'sentences', 'none');
        hint('spellcheck', suggestions, 'true', 'false');
        hint('autocomplete', suggestions, 'on', 'off');
    }

    function getTextInputElementSelection(text) {
        const start = textInputElement.selectionStart ?? text.length;
        const end = textInputElement.selectionEnd ?? start;
        return textInputElement.selectionDirection === 'backward'
            ? { anchor: end, caret: start }
            : { anchor: start, caret: end };
    }

    function dispatchNativeTextInput(method, ...args) {
        if (!inputHost || !textInputEnabled) return;
        clipboardPasteRequest = null;
        const session = textInputSession;
        let accepted;
        // Reconcile the DOM before the next input event can compute a replacement.
        try { accepted = inputHost.invokeMethod(method, ...args); } catch {}
        if (!textInputEnabled || session !== textInputSession) return;
        if (accepted) {
            updateTextInputState(normalizeTextInputState(accepted));
            positionImeElement(accepted);
        }
        if (!textCompositionActive) applyStateToTextInputElement();
    }

    function synchronizeTextInput(event) {
        if (!textInputElement || !textInputState || event?.isComposing || textCompositionActive) {
            return;
        }

        const text = textInputElement.value;
        const previous = nativeInputValue();
        const selection = getTextInputElementSelection(text);
        const anchor = selection.anchor;
        const caret = selection.caret;
        if (text === previous) {
            if (anchor !== textInputState.anchor || caret !== textInputState.caret)
                dispatchNativeTextInput('DispatchTextSelection', anchor, caret);
            return;
        }

        let prefix = 0;
        const prefixLimit = Math.min(previous.length, text.length);
        while (prefix < prefixLimit && previous[prefix] === text[prefix]) {
            prefix++;
        }
        prefix = Math.min(normalizeUtf16Index(previous, prefix), normalizeUtf16Index(text, prefix));
        let suffix = 0;
        while (
            suffix < previous.length - prefix &&
            suffix < text.length - prefix &&
            previous[previous.length - suffix - 1] === text[text.length - suffix - 1]
        ) {
            suffix++;
        }
        const oldEnd = previous.length - suffix;
        const newEnd = text.length - suffix;
        if (normalizeUtf16Index(previous, oldEnd) !== oldEnd || normalizeUtf16Index(text, newEnd) !== newEnd) suffix--;

        dispatchNativeTextInput(
            'DispatchTextEdit',
            prefix,
            previous.length - suffix,
            text.substring(prefix, text.length - suffix),
            anchor,
            caret,
        );
    }

    function positionImeElement(state) {
        if (!imeElement || !canvas || !state) {
            return;
        }

        const caret = valueOf(state, 'caretRectangle', 'CaretRectangle', null);
        if (!caret) return;
        const x = valueOf(caret, 'x', 'X', 0);
        const y = valueOf(caret, 'y', 'Y', 0);
        const rect = canvas.getBoundingClientRect();
        imeElement.style.left = `${rect.left + (x * rect.width) / Math.max(1, canvas.width)}px`;
        imeElement.style.top = `${rect.top + (y * rect.height) / Math.max(1, canvas.height)}px`;
    }

    function focusTextInputElement(respectAccessibilityFocus = false) {
        if (respectAccessibilityFocus && document.activeElement?.closest('[data-wind-accessibility]')) return;
        const useVirtualKeyboard = 'ontouchstart' in window;
        const target = useVirtualKeyboard || keyboardOptions.secure ? textInputElement : imeElement;
        if (!target) {
            return;
        }

        try {
            target.focus({ preventScroll: true });
        } catch {
            target.focus();
        }
        if (useVirtualKeyboard) {
            try {
                navigator.virtualKeyboard?.show();
            } catch {}
        }
    }

    function setTextInputEnabled(enabled, state) {
        const wasEnabled = textInputEnabled;
        textInputEnabled = enabled === true;
        const switchEditor = textInputEnabled && !!state?.secure !== !!keyboardOptions.secure;
        if (wasEnabled !== textInputEnabled || switchEditor) {
            textInputSession++;
            textCompositionActive = false;
            pendingTextCompositionEnd = null;
            textInputPressedKeys.clear();
            clipboardPasteRequest = null;
        }
        updateTextInputState(textInputEnabled ? normalizeTextInputState(state) : null);
        if (!textInputElement || !imeElement) {
            return;
        }

        if (textInputEnabled) {
            if (switchEditor) {
                const previous = textInputElement;
                textInputElement = state.secure ? passwordEditor : plainEditor;
                keyboardOptions = { secure: state.secure };
                previous.style.display = 'none';
                previous.value = '';
                imeElement.innerHTML = '';
            }
            configureKeyboard(state);
            positionImeElement(state);
            textInputElement.style.display = 'ontouchstart' in window || state.secure ? 'block' : 'none';
            if (!textCompositionActive && !pendingTextCompositionEnd) {
                applyStateToTextInputElement();
            }
            imeElement.style.display = state.secure ? 'none' : 'block';
            if (!wasEnabled || switchEditor) {
                focusTextInputElement(true);
                // Switching editors may leave the keyboard open without a geometry event.
                requestSurfaceSizeRefresh();
            }
        } else {
            textCompositionActive = false;
            imeElement.innerHTML = '';
            imeElement.style.display = 'none';
            textInputElement.style.display = 'none';
            textInputElement.value = '';
            textInputElement = plainEditor;
            keyboardOptions = {};
            reportedTextInputOcclusion = 0;
            try {
                navigator.virtualKeyboard?.hide();
            } catch {}
            focusCanvas();
        }
    }

    function attachTextInputElement() {
        textInputElement = plainEditor = document.createElement('textarea');
        textInputElement.rows = 1;
        textInputElement.tabIndex = -1;
        textInputElement.setAttribute('aria-label', 'Game text input');
        Object.assign(textInputElement.style, {
            display: 'none',
            position: 'absolute',
            zIndex: '-1',
            // Chromium needs a layout box to advance the native textarea caret.
            width: '1px',
            height: '1px',
            fontSize: '16px',
            opacity: '0',
            pointerEvents: 'none',
            padding: '0',
            margin: '0',
            border: '0',
            outline: 'none',
            background: 'transparent',
        });
        passwordEditor = document.createElement('input');
        passwordEditor.type = 'password';
        passwordEditor.tabIndex = -1;
        passwordEditor.setAttribute('aria-label', 'Game password input');
        passwordEditor.style.cssText = plainEditor.style.cssText;
        for (const action of ['copy', 'cut', 'dragstart']) passwordEditor.addEventListener(action, event => event.preventDefault());
        stage.insertAdjacentElement('beforebegin', passwordEditor);
        stage.insertAdjacentElement('beforebegin', textInputElement);

        imeElement = document.createElement('div');
        imeElement.contentEditable = 'true';
        imeElement.tabIndex = -1;
        Object.assign(imeElement.style, {
            display: 'none',
            position: 'fixed',
            left: '0',
            top: '0',
            width: '100%',
            height: '40px',
            opacity: '0',
            pointerEvents: 'none',
            fontSize: '1px',
            textAlign: 'left',
        });
        stage.appendChild(imeElement);

        const compositionStart = () => {
            clipboardPasteRequest = null;
            textCompositionActive = true;
            textInputPressedKeys.clear();
            clearKeyboardInput();
            inputHost?.invokeMethodAsync('DispatchTextComposition', '', 0, 0).catch(() => {});
        };
        const compositionUpdate = (event) => {
            const text = event.data || '';
            inputHost?.invokeMethodAsync('DispatchTextComposition', text, text.length, 0).catch(() => {});
        };
        function finishTextComposition(pending) {
            if (!pending || pendingTextCompositionEnd !== pending) return;
            // Commit the textarea before clearing preedit. Clearing it can push the
            // engine's old text and selection back to the DOM on the same call.
            const nativeText = textInputElement.value;
            const { anchor, caret } = getTextInputElementSelection(nativeText);
            const session = textInputSession;
            synchronizeTextInput();
            if (pendingTextCompositionEnd !== pending) return;
            pendingTextCompositionEnd = null;
            // Some Android keyboards send a line break with the final
            // composing input and immediately re-mark the committed word after
            // the single-line editor strips that line break.
            if (pending.lineBreak && pending.text && session === textInputSession &&
                textInputState && !textInputState.multiline && anchor === caret &&
                nativeText[caret - 1] === '\n' && textInputState.caret === caret - 1 &&
                textInputState.anchor === textInputState.caret &&
                textInputState.text === nativeText.slice(0, caret - 1) + nativeText.slice(caret)) {
                rememberPossibleRemark(pending.text);
            }
            inputHost?.invokeMethodAsync('DispatchTextComposition', '', 0, 0).catch(() => {});
        }
        let textareaComposition = null;
        let possibleRemark = null;
        function rememberPossibleRemark(expectedText = null) {
            possibleRemark = {
                session: textInputSession, text: textInputState.text, caret: textInputState.caret,
                time: performance.now(), expectedText,
            };
        }
        function sendTextareaComposition(composition, text, range = composition.range) {
            if (range) {
                inputHost?.invokeMethodAsync('DispatchTextCompositionRange', text, text.length, 0,
                    ...range).catch(() => {});
            } else {
                compositionUpdate({ data: text });
            }
        }

        function inferTextareaCompositionRange(baseline, value, text, caret) {
            // Some IMEs reopen a committed word without exposing a selection.
            // The first composing input shows the actual replacement in the DOM.
            // Check the entire prefix and suffix; matching just a word before the
            // caret would mistake genuine repeated input for a replacement.
            const start = caret - text.length;
            const end = baseline.length - (value.length - caret);
            if (start < 0 || start > end || value.slice(start, caret) !== text ||
                normalizeUtf16Index(baseline, start) !== start ||
                normalizeUtf16Index(baseline, end) !== end ||
                baseline.slice(0, start) !== value.slice(0, start) ||
                baseline.slice(end) !== value.slice(caret)) return null;
            return [start, end];
        }

        addTextInputListener('compositionstart', () => {
            const session = textInputSession;
            finishTextComposition(pendingTextCompositionEnd);
            textareaComposition = null;
            if (!textInputEnabled || session !== textInputSession) return;
            const remark = possibleRemark;
            possibleRemark = null;
            const baseline = textInputState?.text ?? '';
            const { anchor, caret } = getTextInputElementSelection(textInputElement.value);
            const canRemark = remark?.session === session && performance.now() - remark.time < 100 &&
                remark.text === baseline && textInputElement.value === baseline && anchor === caret && caret === remark.caret;
            const composition = textareaComposition = {
                session, baseline, remark: canRemark ? remark : null, lineBreak: false, range: null, pending: null,
            };
            // A soft keyboard can reopen a committed word. The textarea selects
            // that word for composition without moving the game editor's caret.
            if (textInputState) {
                const value = textInputElement.value;
                const { anchor, caret } = getTextInputElementSelection(value);
                const start = Math.min(anchor, caret);
                const end = Math.max(anchor, caret);
                // A native edit after the word (e.g. deleting its trailing space)
                // does not change the offsets of the selected word.
                if (start !== end && value.slice(0, end) === textInputState.text.slice(0, end)) {
                    composition.range = [start, end];
                }
            }
            compositionStart();
        });
        addTextInputListener('compositionupdate', (event) => {
            const composition = textareaComposition;
            if (!textInputEnabled || !textCompositionActive || composition?.session !== textInputSession) return;
            const text = event.data || '';
            if (composition.range || !composition.baseline) {
                sendTextareaComposition(composition, text);
                return;
            }
            // On Chromium, compositionupdate precedes the textarea mutation.
            // Hold preedit until input, so the engine never paints it next to
            // the word it replaces. Fall back for browsers that emit no input.
            const pending = composition.pending = { text };
            window.setTimeout(() => {
                if (textareaComposition !== composition || composition.session !== textInputSession ||
                    composition.pending !== pending || !textCompositionActive) return;
                composition.pending = null;
                const value = textInputElement.value;
                const { anchor, caret } = getTextInputElementSelection(value);
                // Android IMEs can mark existing text after a native edit
                // without firing input. Let later real input establish its own range.
                const remark = composition.remark;
                const range = remark && text && (remark.expectedText === null || remark.expectedText === text) &&
                    anchor === caret && value === composition.baseline
                    ? inferTextareaCompositionRange(composition.baseline, value, text, caret)
                    : null;
                sendTextareaComposition(composition, text, range);
            }, 0);
        });
        addTextInputListener('compositionend', (event) => {
            const lineBreak = textareaComposition?.session === textInputSession && textareaComposition.lineBreak;
            textareaComposition = null;
            textCompositionActive = false;
            if (!textInputEnabled) return;
            const pending = pendingTextCompositionEnd = { lineBreak, text: event.data };
            // Some browsers publish the final textarea value after compositionend.
            // Until then, the textarea still owns the text and caret.
            window.setTimeout(() => finishTextComposition(pending), 0);
        });
        addTextInputListener('beforeinput', (event) => {
            if (!textInputEnabled || (textInputState?.multiline && !keyboardOptions.submitOnEnter && !keyboardOptions.secure) ||
                (event.inputType !== 'insertLineBreak' && event.inputType !== 'insertParagraph')) return;
            if (textCompositionActive || event.isComposing) {
                if (textareaComposition?.session === textInputSession) textareaComposition.lineBreak = true;
                return;
            }
            event.preventDefault();
            inputHost?.invokeMethodAsync('DispatchTextInput', '\r').catch(() => {});
        });
        addTextInputListener('input', (event) => {
            possibleRemark = null;
            const isBackwardDeletion = !textCompositionActive && !event.isComposing && event.inputType === 'deleteContentBackward';
            const prior = isBackwardDeletion ? textInputState : null;
            const session = textInputSession;
            const composition = textareaComposition;
            if (textInputEnabled && textCompositionActive && composition?.session === textInputSession &&
                (event.isComposing || event.inputType === 'insertCompositionText') && composition.pending) {
                const { text } = composition.pending;
                composition.pending = null;
                const value = textInputElement.value;
                const { anchor, caret } = getTextInputElementSelection(value);
                if (!composition.range && text && anchor === caret) {
                    composition.range = inferTextareaCompositionRange(composition.baseline, value, text, caret);
                }
                sendTextareaComposition(composition, text);
            }
            synchronizeTextInput(event);
            if (prior && textInputState && session === textInputSession && textInputState.text.length < prior.text.length &&
                textInputState.anchor === textInputState.caret) {
                rememberPossibleRemark();
            }
        });
        addTextInputListener('select', synchronizeTextInput);

        addImeListener('compositionstart', compositionStart);
        addImeListener('compositionupdate', compositionUpdate);
        addImeListener('compositionend', (event) => {
            textCompositionActive = false;
            inputHost?.invokeMethodAsync('DispatchTextComposition', '', 0, 0).catch(() => {});
            if (event.data) {
                inputHost?.invokeMethodAsync('DispatchTextInput', event.data).catch(() => {});
            }
            imeElement.innerHTML = '';
        });

        const handleTextKeyDown = (event) => {
            if (event.isComposing || textCompositionActive || event.keyCode === 229) {
                return;
            }

            if (handleTextCommandShortcut(event)) {
                return;
            }

            textInputPressedKeys.add(event.code || event.key);
            sendKeyboardInput(event, true, false);
        };
        const handleTextKeyUp = (event) => {
            const key = event.code || event.key;
            if (textInputPressedKeys.delete(key)) {
                sendKeyboardInput(event, false, true);
            }
        };
        addTextInputListener('keydown', (event) => {
            possibleRemark = null;
            if (handleTextCommandShortcut(event)) {
                return;
            }
            if (event.key === 'Enter' && textInputState?.multiline && !keyboardOptions.submitOnEnter && !keyboardOptions.secure) return;
            if (event.key === 'Enter' || event.key === 'Tab' || event.key === 'Escape' || event.key === 'Shift') {
                handleTextKeyDown(event);
            }
        });
        addTextInputListener('keyup', handleTextKeyUp);
        addImeListener('keydown', handleTextKeyDown);
        addImeListener('keyup', handleTextKeyUp);

        const clearTextKeys = () => {
            textInputPressedKeys.clear();
            clearKeyboardInput();
        };
        addTextInputListener('blur', clearTextKeys);
        addImeListener('blur', clearTextKeys);

        addWindowInputListener('paste', (event) => {
            if (!inputHost || !event.clipboardData) {
                return;
            }

            event.preventDefault();
            const text = event.clipboardData.getData('text');
            const request = clipboardPasteRequest && !clipboardPasteRequest.handled ? clipboardPasteRequest : beginClipboardPaste();
            dispatchClipboardPaste(request, text);
            window.setTimeout(() => {
                if (!textCompositionActive && imeElement) {
                    imeElement.innerHTML = '';
                }
            }, 0);
        });
    }

    async function setClipboardText(text) {
        try {
            if (!navigator.clipboard?.writeText) return false;
            await navigator.clipboard.writeText(text ?? '');
            return true;
        } catch {
            return false;
        }
    }

    function clearKeyboardInput() {
        if (!inputHost) {
            return;
        }

        inputHost.invokeMethodAsync('ClearKeyboardInput').catch(() => {});
    }

    function clearPointerInput() {
        const capturedPointers = [...touchPointers];
        touchPointers.clear();
        if (activeMousePointerId !== null) {
            capturedPointers.push(activeMousePointerId);
            ignoredMousePointers.add(activeMousePointerId);
        }
        activeMousePointerId = null;
        pointerButtons = 0;
        if (inputHost) {
            inputHost.invokeMethodAsync('ClearPointerInput').catch(() => {});
        }
        // 先移除跟踪，再释放捕获，正常清理触发的 lostpointercapture 不得二次取消。
        for (const pointerId of capturedPointers) releasePointerCapture(pointerId);
    }

    function resetInput() {
        clipboardPasteRequest = null;
        clearKeyboardInput();
        clearPointerInput();
        inputHost?.invokeMethodAsync('ResetInput').catch(() => {});
    }

    function attachInputHandlers(dotNetHost) {
        inputHost = dotNetHost || null;
        if (!canvas || !inputHost) {
            return;
        }

        canvas.tabIndex = 0;
        canvas.style.touchAction = 'none';
        canvas.style.webkitUserSelect = 'none';
        canvas.style.webkitTouchCallout = 'none';
        canvas.style.webkitTapHighlightColor = 'transparent';
        attachTextInputElement();
        // Android 长按可能先触发系统触摸手势；在原生 touch 事件阶段阻止它，
        // 游戏输入仍完全由下面的 Pointer Events 处理，避免重复发送按下/抬起。
        for (const type of ['touchstart', 'touchmove', 'touchend', 'selectstart', 'dragstart']) {
            addInputListener(
                type,
                (event) => {
                    if (event.cancelable) event.preventDefault();
                },
                { passive: false },
            );
        }
        addInputListener('contextmenu', (event) => {
            event.preventDefault();
        });
        addInputListener('pointerdown', (event) => {
            clipboardPasteRequest = null;
            audioHost.unlock();
            retryPendingFullScreenRequest();
            if (event.pointerType === 'touch') {
                if (activeMousePointerId !== null || pointerButtons !== 0) clearPointerInput();
                touchInputMode = true;
                touchPointers.add(event.pointerId);
            } else {
                if (
                    touchPointers.size > 0 ||
                    (activeMousePointerId !== null && activeMousePointerId !== event.pointerId)
                )
                    clearPointerInput();
                ignoredMousePointers.delete(event.pointerId);
                activeMousePointerId = event.pointerId;
            }
            try {
                if (!textInputEnabled) {
                    canvas.focus({ preventScroll: true });
                } else if (event.button === 0 && event.isPrimary !== false) {
                    // A dismissed keyboard can leave its editor focused. Only a direct hit may reopen it.
                    const point = mapPointer(event);
                    if (inputHost.invokeMethod('HitTestFocusedTextInput', point.x, point.y)) {
                        focusTextInputElement();
                    } else if (event.pointerType === 'touch' &&
                        (document.activeElement === textInputElement || document.activeElement === imeElement) &&
                        measureTextInputOcclusion() === 0) {
                        // Android Back can hide the IME without blurring its editor. Chromium can show it
                        // again on touchend. Release DOM focus only, keeping the engine's selection intact.
                        canvas.focus({ preventScroll: true });
                    }
                }
            } catch {}
            try {
                canvas.setPointerCapture(event.pointerId);
            } catch {}

            if (event.pointerType === 'touch') {
                sendTouchInput(event, 0);
            } else {
                sendPointerInput(event, buttonsFromPointerEvent(event), 0);
            }
            event.preventDefault();
        });
        addInputListener('pointermove', (event) => {
            if (event.pointerType === 'touch') {
                if (!touchPointers.has(event.pointerId)) return;
                sendTouchInput(event, 1);
            } else {
                if (ignoredMousePointers.has(event.pointerId)) {
                    if (event.buttons) return;
                    ignoredMousePointers.delete(event.pointerId);
                }
                // 未在画布内开始的按压不能仅凭拖入事件生成缺少捕获的点击。
                if (event.buttons && activeMousePointerId !== event.pointerId) return;
                if (activeMousePointerId !== null && activeMousePointerId !== event.pointerId) clearPointerInput();
                sendPointerInput(event, buttonsFromPointerEvent(event), 0);
            }
            event.preventDefault();
        });
        addInputListener('pointerup', (event) => {
            if (event.pointerType === 'touch') {
                if (!touchPointers.delete(event.pointerId)) return;
                sendTouchInput(event, 2);
            } else {
                if (ignoredMousePointers.delete(event.pointerId)) return;
                if (activeMousePointerId !== event.pointerId) return;
                activeMousePointerId = null;
                sendPointerInput(event, buttonsFromPointerEvent(event), 0);
            }
            releasePointerCapture(event.pointerId);

            event.preventDefault();
        });
        const cancelPointer = (event) => {
            if (event.pointerType === 'touch') {
                if (!touchPointers.delete(event.pointerId)) return;
                sendTouchInput(event, 3);
                releasePointerCapture(event.pointerId);
            } else {
                if (activeMousePointerId !== event.pointerId) return;
                clearPointerInput();
            }
            event.preventDefault();
        };
        addInputListener('pointercancel', cancelPointer);
        addInputListener('lostpointercapture', cancelPointer);
        addInputListener('pointerleave', (event) => {
            if (
                event.pointerType === 'touch' ||
                touchInputMode ||
                ignoredMousePointers.has(event.pointerId) ||
                (event.buttons || 0) !== 0
            ) {
                return;
            }

            pointerButtons = 0;
            sendPointerInput(event, pointerButtons, 0);
        });
        addInputListener(
            'wheel',
            (event) => {
                const wheelDelta = event.deltaY < 0 ? 120 : event.deltaY > 0 ? -120 : 0;
                sendPointerInput(event, pointerButtons, wheelDelta, Math.sign(event.deltaX || 0) * 120);
                event.preventDefault();
            },
            { passive: false },
        );
        addInputListener('keydown', (event) => {
            audioHost.unlock();
            retryPendingFullScreenRequest();
            if (event.isComposing || textCompositionActive || event.keyCode === 229) {
                return;
            }
            if (!handleTextCommandShortcut(event)) {
                sendKeyboardInput(event, true);
            }
        });
        addInputListener('keyup', (event) => {
            sendKeyboardInput(event, false);
        });
        addInputListener('blur', () => {
            clearKeyboardInput();
        });
        addWindowInputListener('blur', resetInput);
        addDocumentInputListener('visibilitychange', () => {
            if (document.visibilityState !== 'visible') {
                resetInput();
            }
        });
    }

    function focusCanvas() {
        if (textInputEnabled) {
            focusTextInputElement();
            return;
        }

        const focusTarget = canvas;
        if (!focusTarget) {
            return;
        }

        try {
            focusTarget.focus({ preventScroll: true });
        } catch {
            focusTarget.focus();
        }
    }

    function stopRuntimeLoop() {
        ++runtimeGeneration;
        runtimeLoopRunning = false;
        runtimeLoopHost = null;
        runtimeLoopLastTime = 0;
        runtimeLoopInFlight = false;
        runtimeDisplayDriven = false;
        runtimeUseDisplayTiming = null;
        if (runtimeLoopTimer !== null) window.clearTimeout(runtimeLoopTimer);
        if (runtimeAnimationFrame !== null) window.cancelAnimationFrame(runtimeAnimationFrame);
        runtimeLoopTimer = runtimeAnimationFrame = null;
    }

    function scheduleRuntimeLoop(delayMs) {
        if (!runtimeLoopRunning || runtimeLoopInFlight) return;
        const generation = runtimeGeneration;
        if (!runtimeDisplayDriven && runtimeUseDisplayTiming?.() && typeof window.requestAnimationFrame === 'function') {
            runtimeDisplayDriven = true;
            runtimeLoopLastTime = 0;
        }
        // Only the renderer switches to RAF. The coalesced AppLoop task in wind-browser stays independent.
        if (runtimeDisplayDriven)
            runtimeAnimationFrame = window.requestAnimationFrame(time => runRuntimeLoop(generation, time));
        else
            runtimeLoopTimer = window.setTimeout(() => runRuntimeLoop(generation, performance.now()), Math.max(0, delayMs));
    }

    async function runRuntimeLoop(generation, now) {
        if (generation !== runtimeGeneration || !runtimeLoopRunning || runtimeLoopInFlight) return;
        runtimeLoopTimer = runtimeAnimationFrame = null;
        const elapsed = runtimeLoopLastTime ? Math.min(250, Math.max(0, now - runtimeLoopLastTime)) : 0;
        runtimeLoopLastTime = now;
        runtimeLoopInFlight = true;
        try {
            const running = await runtimeLoopHost.invokeMethodAsync('Frame', elapsed / 1000);
            if (generation !== runtimeGeneration) return;
            if (!running) { stopRuntimeLoop(); return; }
        } catch (error) {
            if (generation !== runtimeGeneration) return;
            stopRuntimeLoop();
            throw error;
        } finally {
            if (generation === runtimeGeneration) runtimeLoopInFlight = false;
        }
        scheduleRuntimeLoop(runtimeLoopFrameMs - (performance.now() - now));
    }

    function setCursor(cursor) {
        if (canvas) {
            canvas.style.cursor = cursor || 'default';
        }
    }

    return {
        initialize: (element, stageElement, dotNetHost, externalRenderer = false) => {
            detachInputHandlers();
            canvas = element;
            canvas.style.cursor = 'default';
            stage = stageElement || element.parentElement;
            externalRendererActive = !!externalRenderer;
            const initialSurfaceSize = synchronizeSurfaceSize();
            if (!externalRendererActive) {
                const contextOptions = {
                    alpha: false,
                    antialias: false,
                    depth: true,
                    stencil: false,
                    preserveDrawingBuffer: false,
                };
                uniformValues = new WeakMap();
                effectUniformBytes = null;
                gl = canvas.getContext('webgl2', contextOptions) || canvas.getContext('webgl', contextOptions);
                if (!gl) {
                    throw new GraphicsUnavailable('WebGL is not available in this browser.');
                }

                extensionCache.clear();
                drawBuffersExtension = gl.drawBuffers ? null : gl.getExtension('WEBGL_draw_buffers');
                program = createProgram();
                vertexBuffer = gl.createBuffer();
                renderEffectUniformBuffer = typeof gl.bindBufferBase === 'function' ? gl.createBuffer() : null;
                positionLocation = gl.getAttribLocation(program, 'a_position');
                texCoordLocation = gl.getAttribLocation(program, 'a_texCoord');
                colorLocation = gl.getAttribLocation(program, 'a_color');
                resolutionLocation = gl.getUniformLocation(program, 'u_resolution');
                textureUniformLocation = gl.getUniformLocation(program, 'u_texture');
                useTextureUniformLocation = gl.getUniformLocation(program, 'u_useTexture');
                gl.bindBuffer(gl.ARRAY_BUFFER, vertexBuffer);
                whiteTexture = createTexture(1, 1, new Uint8Array([255, 255, 255, 255]));
                if (!whiteTexture) {
                    throw new Error('Failed to create the WebGL fallback texture.');
                }
                status = 'WebGL ready';
            } else {
                gl = null;
                status = 'WebGPU ready';
            }
            clearStage();
            attachInputHandlers(dotNetHost);
            attachResizeHandlers();
            attachFullScreenHandlers();
            return initialSurfaceSize;
        },
        setStatus: (value) => {
            status = value || status;
            clearStage();
        },
        presentFrame: (frame) => {
            if (!canvas) {
                return;
            }

            status = valueOf(frame, 'status', 'Status', status);
            const width = valueOf(frame, 'width', 'Width', canvas.width);
            const height = valueOf(frame, 'height', 'Height', canvas.height);
            if (
                (canvas.width !== width || canvas.height !== height) &&
                width === surfaceWidth &&
                height === surfaceHeight
            ) {
                applySurfaceSize(
                    {
                        width,
                        height,
                        cssWidth: surfaceCssWidth,
                        cssHeight: surfaceCssHeight,
                        pixelRatio: surfacePixelRatio,
                    },
                    false,
                );
            }
        },
        allocateTexture,
        allocateMultisampleTexture,
        uploadTextureFromWasm,
        getMaxTextureSize: () => gl.getParameter(gl.MAX_TEXTURE_SIZE),
        getApiVersion: () => !gl ? 0 : gl.drawBuffers ? 200 : 100,
        getMaxColorTargets: () => gl.drawBuffers ? Math.min(gl.getParameter(gl.MAX_COLOR_ATTACHMENTS), gl.getParameter(gl.MAX_DRAW_BUFFERS)) :
            drawBuffersExtension ? Math.min(gl.getParameter(drawBuffersExtension.MAX_COLOR_ATTACHMENTS_WEBGL), gl.getParameter(drawBuffersExtension.MAX_DRAW_BUFFERS_WEBGL)) : 1,
        supportsAssetTexture,
        uploadAssetMip,
        readTextureFromWasm,
        deleteTexture,
        clearWebGL,
        meshRenderer,
        submitDrawsFromWasm,
        createRenderEffectProgram,
        deleteRenderEffectProgram,
        flushWebGL,
        resetRuntimeClock: () => { runtimeLoopLastTime = 0; },
        startRuntimeLoop: (dotNetHost, targetFramesPerSecond, useDisplayTiming = null) => {
            stopRuntimeLoop();
            runtimeLoopHost = dotNetHost || inputHost;
            runtimeUseDisplayTiming = useDisplayTiming;
            runtimeLoopFrameMs = 1000 / Math.max(1, targetFramesPerSecond || 100);
            runtimeLoopLastTime = performance.now();
            runtimeLoopRunning = true;
            scheduleRuntimeLoop(0);
        },
        stopRuntimeLoop,
        refreshLayout: requestSurfaceSizeRefresh,
        getDevicePixelRatio,
        synchronizeSurfaceSize,
        focusCanvas,
        setCursor,
        clipboard: {
            setText: setClipboardText,
        },
        setTextInputEnabled,
        canToggleFullScreen: () => !!getFullScreenRequest(stage || document.documentElement) &&
            (document.fullscreenEnabled ?? document.webkitFullscreenEnabled ?? true),
        setFullScreen,
        toggleFullScreen: () => setFullScreen(!isStageFullScreen()),
        isFullScreen: () => isStageFullScreen(),
        isPhoneDevice,
        getPreferredLanguage,
        setDocumentLanguage,
        vibration: vibrationHost,
        audio: audioHost,
        dispose: () => {
            stopRuntimeLoop();
            audioHost.dispose();
            detachInputHandlers();
            if (canvas) {
                canvas.style.cursor = '';
            }
            inputHost = null;
            pointerButtons = 0;
            if (gl) {
                meshes?.dispose();
                meshes = null;
                for (const id of textures.keys()) deleteTexture(id);
                if (whiteTexture) {
                    gl.deleteTexture(whiteTexture);
                }

                if (vertexBuffer) {
                    gl.deleteBuffer(vertexBuffer);
                }

                if (renderEffectUniformBuffer) {
                    gl.deleteBuffer(renderEffectUniformBuffer);
                }

                for (const entry of renderEffectPrograms.values()) {
                    gl.deleteProgram(entry.program);
                }

                renderEffectPrograms.clear();

                if (program) {
                    gl.deleteProgram(program);
                }
            }

            canvas = null;
            stage = null;
            uniformValues = new WeakMap();
            effectUniformBytes = null;
            gl = null;
            externalRendererActive = false;
            program = null;
            vertexBuffer = null;
            renderEffectUniformBuffer = null;
            nextRenderEffectProgramId = 1;
            whiteTexture = null;
            positionLocation = -1;
            texCoordLocation = -1;
            colorLocation = -1;
            resolutionLocation = null;
            textureUniformLocation = null;
            useTextureUniformLocation = null;
            currentBlendMode = null;
        },
    };
}
