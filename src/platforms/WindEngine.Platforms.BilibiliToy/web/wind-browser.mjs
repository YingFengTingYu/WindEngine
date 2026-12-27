import { toyClient, fetchToyAsset } from './wind-toy.mjs';
import { createNotifications } from './wind-notifications.mjs';
import { createMicrophone } from './wind-microphone.mjs';
import { createSpeechController } from './wind-speech.mjs';
import { createBrowserSurface } from './wind-surface.mjs';
import { browserBackend, initializeBrowserGraphics } from './wind-graphics.mjs';
import { createWebGPU } from './wind-webgpu.mjs';
import { createGamepadPoller } from './wind-gamepad.mjs';
import { openGameStorage } from './wind-storage.mjs';
import { openBrowserAssets, preloadCatalogs } from './wind-assets.mjs';
import { createBrowserInteraction } from './wind-interaction.mjs';
import { createBrowserAccessibility } from './wind-accessibility.mjs';

// Privacy-rounded system RAM hint. Browsers need not expose it.
export function getDeviceMemoryMiB(navigator = globalThis.navigator) {
    const gib = navigator?.deviceMemory;
    return Number.isFinite(gib) && gib > 0 ? Math.floor(Math.min(gib, 1024) * 1024) : 0;
}

// Toy reports CSS pixels, including the capsule. Zero is authoritative when the container already
// reserves space. The surface probe falls back to CSS env() until a complete SDK state arrives.
export function bindSafeArea(element, subscribe, refresh) {
    const edges = ['top', 'right', 'bottom', 'left'];
    const names = edges.map(side => '--wind-safe-area-' + side);
    const style = element.style;
    const previous = names.map(name => [style.getPropertyValue(name), style.getPropertyPriority(name)]);
    let closed = false;
    const off = subscribe(area => {
        if (closed || !edges.every(side => Number.isFinite(area?.[side]) && area[side] >= 0)) return;
        edges.forEach((side, index) =>
            style.setProperty(names[index], `${area[side]}px`));
        refresh();
    });
    return () => {
        if (closed) return;
        closed = true;
        names.forEach((name, i) => style.setProperty(name, ...previous[i]));
        off?.();
    };
}

const catalogList = new URL('./wind-assets/catalogs.list', import.meta.url);
export function prepareToyAssets() {
    return preloadCatalogs(catalogList, fetchToyAsset);
}

// The application supplies the canvas, WASM memory view and a game-specific settings namespace.
export async function createBrowserHost({
    canvas,
    stage = canvas.parentElement,
    memory,
    backend = 'auto',
    settingsKey,
    fileSystem,
    fetchAsset = fetchToyAsset,
    onStage,
    hitTestFocusedTextInput = (session, x, y) => session.hitTestFocusedTextInput?.(x, y) ?? false,
    updateTextInputOcclusion = (session, height) => session.updateTextInputOcclusion?.(height),
    updateSurfaceMetrics = (session, width, height, ...insets) => {
        if (typeof session.updateSurfaceMetrics === 'function') session.updateSurfaceMetrics(width, height, ...insets);
        else session.updateSurfaceSize(width, height);
    },
}) {
    if (!settingsKey) throw new Error('A game-specific settingsKey is required.');
    backend = browserBackend(backend);
    const storage = await openGameStorage(settingsKey, fileSystem);
    let packages;
    const surface = createBrowserSurface(memory);
    const microphone = createMicrophone(memory);
    let disconnectSafeArea;
    let gpu;
    const gamepads = createGamepadPoller(navigator, () => !document.hidden && document.hasFocus());
    const speech = createSpeechController({ synthesis: globalThis.speechSynthesis, Utterance: globalThis.SpeechSynthesisUtterance });
    let session = null;
    let disposed = false;
    let accessibility;
    const notifications = createNotifications(settingsKey, payload => session?.activateNotification(payload));
    const interaction = createBrowserInteraction((...args) => {
        if (!disposed) session?.completeInteraction(...args);
    }, surface.clipboard.setText);
    let loopTimer = null;
    const requestLoopPump = () => {
        if (disposed || loopTimer !== null) return;
        // A task, rather than a microtask or animation frame: yields to rendering and
        // still services continuations when requestAnimationFrame is paused.
        loopTimer = setTimeout(() => {
            loopTimer = null;
            if (!disposed) session?.pumpLoop();
        }, 0);
    };
    function invokeMethod(name, ...args) {
        if (!session || disposed) return undefined;
        if (name === 'HitTestFocusedTextInput') return hitTestFocusedTextInput(session, ...args);
        if (name === 'UpdateTextInputOcclusion') return updateTextInputOcclusion(session, ...args);
        if (name === 'UpdateSurfaceMetrics') return updateSurfaceMetrics(session, ...args);
        if (name === 'Frame') {
            const pads = gamepads.readFour();
            for (let slot = 0; slot < pads.length; slot++) session.updateGamepadSlot(slot, ...pads[slot]);
        }
        if (name === 'DispatchTextCompositionRange' && typeof session.dispatchTextCompositionRange !== 'function') {
            return session.dispatchTextComposition(...args.slice(0, 3));
        }
        return session[name[0].toLowerCase() + name.slice(1)](...args);
    }
    const callbacks = { invokeMethod, async invokeMethodAsync(...args) { return invokeMethod(...args); } };
    try {
        disconnectSafeArea = bindSafeArea(document.documentElement, apply => toyClient.watchSafeArea(apply),
            () => { if (session) surface.refreshLayout(true); });
        const graphics = await initializeBrowserGraphics(canvas, backend,
            backend === 'auto' ? storage.read('settings/graphics.backend') : null,
            () => createWebGPU(memory), (element, external) => surface.initialize(element, stage, callbacks, external));
        ({ canvas, gpu, backend } = graphics);
        const size = graphics.size;
        accessibility = createBrowserAccessibility(canvas, (...args) => session?.performAccessibilityAction(...args));
        const supports = (encoding, levels) => {
            const {w,h} = levels[0];
            if (gpu) return gpu.supportsAssetTexture(encoding, w, h);
            if (encoding.startsWith('pvrtc1-') && ((w & (w-1)) || (h & (h-1)))) return false;
            if (encoding.startsWith('bc') && levels.some((m,i) => (((m.w | m.h) << i) & 3) !== 0)) return false;
            return surface.supportsAssetTexture(encoding);
        };
        onStage?.('assets');
        packages = await openBrowserAssets(catalogList, fetchAsset,
            undefined, settingsKey, storage.retainTextures, supports);
        const bridge = {
            supportsNotifications: notifications.supported,
            requestNotifications: notifications.request,
            replaceNotifications: notifications.replace,
            requestLoopPump,
            beginInteraction: interaction.begin,
            openMicrophone: microphone.open,
            readMicrophone: microphone.read,
            closeMicrophone: microphone.close,
            isSpeechSupported: speech.isSupported,
            getSpeechState: speech.getState,
            getSpeechVoicesJson: speech.getVoicesJson,
            speakText: speech.speak,
            stopSpeech: speech.stop,
            publishAccessibility: accessibility.publish,
            getAssetLength: packages.length,
            readAsset: (path, offset, destination, count) =>
                packages.read(path, offset, memory().subarray(destination >>> 0, (destination >>> 0) + count)),
            allocateTexture: surface.allocateTexture,
            supportsWebGPUAssetTexture: (...args) => gpu.supportsAssetTexture(...args),
            uploadWebGPUAssetMip: (...args) => gpu.uploadAssetMip(...args),
            getWebGLMaxTextureSize: surface.getMaxTextureSize,
            getWebGLApiVersion: surface.getApiVersion,
            getWebGLMaxColorTargets: surface.getMaxColorTargets,
            getWebGPUMaxTextureSize: () => gpu?.getMaxTextureSize() ?? 4096,
            getWebGPUMaxColorTargets: () => gpu?.getMaxColorTargets() ?? 1,
            supportsWebGLAssetTexture: surface.supportsAssetTexture,
            uploadWebGLAssetMip: surface.uploadAssetMip,
            uploadTextureFromWasm: surface.uploadTextureFromWasm,
            readTextureFromWasm: surface.readTextureFromWasm,
            deleteTexture: surface.deleteTexture,
            clearWebGL: surface.clearWebGL,
            createStaticMesh: (useGPU, vp, vc, ip, ic) =>
                (useGPU ? gpu : surface).meshRenderer().createMesh(vp, vc, ip, ic),
            createDynamicMesh: (useGPU, vp, vc, ip, ic) =>
                (useGPU ? gpu : surface).meshRenderer().createMesh(vp, vc, ip, ic, true),
            getMaxSkinJoints: useGPU => (useGPU ? gpu : surface).meshRenderer().maxSkinJoints,
            createSkinnedMesh: (useGPU, vp, vc, ip, ic, weights, jointCount) =>
                (useGPU ? gpu : surface).meshRenderer().createSkinnedMesh(vp, vc, ip, ic, weights, jointCount),
            getMaxMeshInstances: useGPU => (useGPU ? gpu : surface).meshRenderer().maxInstances,
            drawMeshInstances: (useGPU, id, target, w, h, texture, constants, transforms, count) =>
                (useGPU ? gpu : surface).meshRenderer().drawInstances(id, target, w, h, texture, constants, transforms, count),
            drawSkinnedMesh: (useGPU, id, target, w, h, texture, constants, palette, jointCount) =>
                (useGPU ? gpu : surface).meshRenderer().drawSkinnedMesh(id, target, w, h, texture, constants, palette, jointCount),
            updateMeshVertices: (useGPU, id, vp, vc) =>
                (useGPU ? gpu : surface).meshRenderer().updateMesh(id, vp, vc),
            deleteStaticMesh: (useGPU, id) => (useGPU ? gpu : surface).meshRenderer().deleteMesh(id),
            clearMeshDepth: (useGPU, id, w, h, depth) =>
                (useGPU ? gpu : surface).meshRenderer().clearMeshDepth(id, w, h, depth),
            drawStaticMesh: (useGPU, id, target, w, h, texture, constants) =>
                (useGPU ? gpu : surface).meshRenderer().drawMesh(id, target, w, h, texture, constants),
            submitWebGLDraws: surface.submitDrawsFromWasm,
            createWebGLRenderEffectProgram: surface.createRenderEffectProgram,
            deleteWebGLRenderEffectProgram: surface.deleteRenderEffectProgram,
            flushWebGL: surface.flushWebGL,
            setWebGLCursor: surface.setCursor,
            canToggleFullScreen: surface.canToggleFullScreen,
            setWebGLFullScreen: surface.setFullScreen,
            isWebGPUTextureFormatSupported: (...args) => gpu.isTextureFormatSupported(...args),
            allocateWebGPUTexture: (...args) => gpu.allocateTexture(...args),
            getWebGPUComputeLimit: (...args) => gpu.compute.getLimit(...args),
            allocateWebGPUStorageTexture: (...args) => gpu.allocateStorageTexture(...args),
            createWebGPUComputeBuffer: (...args) => gpu.compute.allocateBuffer(...args),
            writeWebGPUComputeBuffer: (...args) => gpu.compute.writeBuffer(...args),
            readWebGPUComputeBufferAsync: (...args) => gpu.compute.readBuffer(...args),
            createWebGPUComputePipeline: (...args) => gpu.compute.createPipeline(...args),
            createWebGPUComputeBindings: (...args) => gpu.compute.createBindings(...args),
            dispatchWebGPUCompute: (...args) => gpu.compute.dispatch(...args),
            deleteWebGPUComputeObject: (...args) => gpu.compute.deleteObject(...args),
            uploadWebGPUTextureFromWasm: (...args) => gpu.uploadTextureFromWasm(...args),
            readWebGPUTextureAsync: (...args) => gpu.readTextureAsync(...args),
            readWebGPUTextureFromWasm: (...args) => gpu.readTextureFromWasm(...args),
            deleteWebGPUTexture: (...args) => gpu.deleteTexture(...args),
            clearWebGPU: (...args) => gpu.clear(...args),
            submitWebGPUDraws: (...args) => gpu.submitDrawsFromWasm(...args),
            createWebGPURenderEffectProgram: (...args) => gpu.createRenderEffectProgram(...args),
            deleteWebGPURenderEffectProgram: (...args) => gpu.deleteRenderEffectProgram(...args),
            flushWebGPU: () => gpu.flush(),
            queueAudioPcm: surface.audio.queuePcm,
            flushAudio: surface.audio.flush,
            getPcmOutputTime: surface.audio.getOutputTime,
            schedulePcm: surface.audio.schedulePcm,
            stopPcmOutput: surface.audio.stopOutput,
            setGamepadMotors: gamepads.vibrate,
            getGamepadControls: gamepads.capabilities,
            setClipboardText: surface.clipboard.setText,
            setTextInputEnabled: (enabled, text, anchor, caret, maxLength, x, y, width, height, multiline,
                secure, inputMode, enterKeyHint, autoCorrect, autoCapitalize, suggestions, submitOnEnter) =>
                surface.setTextInputEnabled(enabled, {
                    text, multiline, secure, inputMode, enterKeyHint, autoCorrect, autoCapitalize, suggestions,
                    submitOnEnter,
                    selectionAnchor: anchor,
                    selectionCaret: caret,
                    maxLength,
                    caretRectangle: { x, y, width, height },
                    controlRectangle: { x, y, width, height },
                }),
            getCacheDirectory: () => storage.cacheDirectory,
            restoreCacheFolder: (name, id) => storage.restore(name).then(
                () => session?.completeCacheFolder(id, ''),
                error => session?.completeCacheFolder(id, String(error))),
            readSetting: storage.read,
            writeSetting: storage.write,
        };
        const activeChanged = () => {
            surface.resetRuntimeClock();
            session?.setActive(!document.hidden && document.hasFocus());
            if (document.hidden || !document.hasFocus()) gamepads.reset();
        };
        const controller = new AbortController();
        window.addEventListener('pointerdown', speech.resume, { capture: true, passive: true, signal: controller.signal });
        window.addEventListener('keydown', speech.resume, { capture: true, signal: controller.signal });
        document.addEventListener('visibilitychange', activeChanged, { signal: controller.signal });
        window.addEventListener('focus', activeChanged, { signal: controller.signal });
        window.addEventListener('blur', activeChanged, { signal: controller.signal });
        window.addEventListener('gamepaddisconnected', event => gamepads.disconnect(event.gamepad), { signal: controller.signal });
        return {
            canvas,
            backend,
            bridge,
            size,
            getDeviceMemoryMiB,
            getSystemLanguage: () => surface.getPreferredLanguage(''),
            allocateMultisampleTexture: (useGpu, id, width, height) => (useGpu ? gpu : surface).allocateMultisampleTexture(id, width, height),
            retainBundle: packages.retain,
            retainBundles: packages.retainBundles,
            retainCatalog: packages.retainCatalog,
            attach(value, framesPerSecond = 60, useDisplayTiming = null) {
                if (session || disposed) throw new Error('Browser host already used.');
                session = value;
                notifications.attach();
                requestLoopPump();
                session.updateSurfaceSize(canvas.width, canvas.height);
                surface.refreshLayout(true);
                activeChanged();
                surface.startRuntimeLoop(callbacks, framesPerSecond, useDisplayTiming);
                surface.focusCanvas();
            },
            dispose() {
                if (disposed) return;
                disposed = true;
                if (loopTimer !== null) clearTimeout(loopTimer);
                loopTimer = null;
                surface.stopRuntimeLoop();
                controller.abort();
                disconnectSafeArea?.();
                gamepads.reset();
                try {
                    session?.dispose();
                } finally {
                    microphone.close();
                    notifications.dispose();
                    interaction.dispose();
                    speech.dispose();
                    accessibility.dispose();
                    surface.dispose();
                    gpu?.dispose();
                    packages.dispose();
                    storage.close();
                    session = null;
                }
            },
        };
    } catch (error) {
        microphone.close();
        disconnectSafeArea?.();
        notifications.dispose();
        interaction.dispose();
        speech.dispose();
        accessibility?.dispose();
        packages?.dispose();
        storage.close();
        surface.dispose();
        gpu?.dispose();
        throw error;
    }
}
