export function connectGravity(canvas, session) {
    const controller = new AbortController();
    const options = { signal: controller.signal, passive: true };
    const radians = Math.PI / 180;
    const standardGravity = 9.80665;
    let lastOrientation = -Infinity;
    let lastMotion = -Infinity;
    let estimate;

    function publish(x, y, z) {
        const angle = (window.screen.orientation?.angle ?? window.orientation ?? 0) * radians;
        const sin = Math.sin(angle);
        const cos = Math.cos(angle);
        session.updateGravity(cos * x - sin * y, sin * x + cos * y, z);
    }

    function fromOrientation(event) {
        if (document.hidden || !Number.isFinite(event.beta) || !Number.isFinite(event.gamma)) return;
        lastOrientation = event.timeStamp;
        const beta = event.beta * radians;
        const gamma = event.gamma * radians;
        const cosBeta = Math.cos(beta);
        publish(standardGravity * cosBeta * Math.sin(gamma), -standardGravity * Math.sin(beta),
            -standardGravity * cosBeta * Math.cos(gamma));
    }

    function fromMotion(event) {
        if (document.hidden || event.timeStamp - lastOrientation < 500) return;
        const force = event.accelerationIncludingGravity;
        if (!force || ![force.x, force.y, force.z].every(Number.isFinite)) return;
        const motion = event.acceleration;
        const fused = motion && [motion.x, motion.y, motion.z].every(Number.isFinite);
        const sample = fused ? [motion.x - force.x, motion.y - force.y, motion.z - force.z]
            : [-force.x, -force.y, -force.z];
        const dt = event.timeStamp - lastMotion;
        if (!estimate || fused || dt > 500 || dt < 0) estimate = sample;
        else {
            const factor = 1 - Math.exp(-dt / 75);
            estimate = estimate.map((value, index) => value + factor * (sample[index] - value));
        }
        lastMotion = event.timeStamp;
        publish(...estimate);
    }

    function reset() {
        estimate = undefined;
        lastOrientation = lastMotion = -Infinity;
        session.updateGravity(NaN, NaN, NaN);
    }

    const permissionRequests = [];
    function listen(api, eventName, listener) {
        if (!api) return;
        const subscribe = () => {
            if (!controller.signal.aborted) window.addEventListener(eventName, listener, options);
        };
        if (typeof api.requestPermission === 'function') {
            permissionRequests.push(async () => {
                try {
                    if (await api.requestPermission() === 'granted') subscribe();
                } catch {
                    // Permission can be denied or restricted by the embedding page.
                }
            });
        } else subscribe();
    }

    listen(window.DeviceOrientationEvent, 'deviceorientation', fromOrientation);
    listen(window.DeviceMotionEvent, 'devicemotion', fromMotion);
    if (permissionRequests.length) {
        canvas.addEventListener('pointerup', () => {
            for (const request of permissionRequests) void request();
        }, { ...options, once: true });
    }
    document.addEventListener('visibilitychange', () => {
        if (document.hidden) reset();
    }, options);
    window.screen.orientation?.addEventListener('change', reset, options);
    return () => {
        controller.abort();
        reset();
    };
}
