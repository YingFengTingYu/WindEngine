const buttonMapping = [
    [0, 0x1000], [1, 0x2000], [2, 0x4000], [3, 0x8000],
    [4, 0x100], [5, 0x200], [8, 0x20], [9, 0x10], [10, 0x40], [11, 0x80],
    [12, 1], [13, 2], [14, 4], [15, 8],
];

// 只接受浏览器已标准化的布局，不猜测未知设备的按钮编号。
export function createGamepadPoller(navigatorSource, isFocused = () => true) {
    let selectedIndex = -1;
    let selectedId = '';
    let generation = 0;
    let selectedPad = null;
    const devicesForPair = [];
    const frame = Array.from({ length: 4 }, () => new Array(9).fill(0));
    const deviceIds = new Map();
    let nextDeviceId = 0;
    const getDeviceId = (pad) => {
        let entry = deviceIds.get(pad.index);
        if (!entry || entry.id !== pad.id) {
            entry = { id: pad.id, value: ++nextDeviceId, nintendo: isNintendoLayout(pad.id), type: classifyGamepad(pad.id) };
            deviceIds.set(pad.index, entry);
        }
        return entry.value;
    };
    const actuators = new Map();
    const disconnected = (out = new Array(9)) => { out.fill(0); out[0] = -1; return out; };
    function disconnect(pad) {
        if (!pad || deviceIds.get(pad.index)?.id !== pad.id) return;
        stopVibration(deviceIds.get(pad.index).value);
        deviceIds.delete(pad.index);
        if (selectedIndex === pad.index && selectedId === pad.id) {
            selectedPad = null;
            selectedIndex = -1;
            selectedId = '';
        }
    }
    const reset = () => {
        for (const id of actuators.keys()) stopVibration(id);
        selectedPad = null;
        devicesForPair.length = 0;
        deviceIds.clear();
        selectedIndex = -1;
        selectedId = '';
    };

    function stopVibration(id) {
        const actuator = actuators.get(id);
        actuators.delete(id);
        try {
            if (typeof actuator?.reset === 'function') {
                Promise.resolve(actuator.reset()).catch(() => {});
            } else if (typeof actuator?.pulse === 'function') {
                Promise.resolve(actuator.pulse(0, 0)).catch(() => {});
            }
        } catch {
            // 断连或浏览器拒绝输出时保持游戏正常运行。
        }
    }

    function findPad(id) {
        return devicesForPair.find(pad => pad.connected && deviceIds.get(pad.index)?.value === id);
    }

    function capabilities(id) {
        const pad = findPad(id);
        if (!pad) return -1;
        const actuator = pad.vibrationActuator ?? pad.hapticActuators?.[0];
        const mode = typeof actuator?.playEffect === 'function' ? 2 : typeof actuator?.pulse === 'function' ? 1 : 0;
        let mask = 0;
        for (const [index, flag] of buttonMapping) if (pad.buttons[index]) mask |= flag;
        const axes = (pad.axes.length >= 2 ? 1 : 0) | (pad.axes.length >= 4 ? 2 : 0) |
            (pad.buttons[6] ? 4 : 0) | (pad.buttons[7] ? 8 : 0);
        return mask | (axes << 16) | (mode << 20);
    }

    function vibrate(deviceId, milliseconds, low = 0.5, high = 0.5) {
        if (milliseconds <= 0) {
            stopVibration(deviceId);
            return true;
        }
        const pad = findPad(deviceId);
        if (!isFocused() || !pad || !Number.isFinite(milliseconds)) return false;
        const actuator = pad.vibrationActuator ?? pad.hapticActuators?.[0];
        if (!actuator) return false;
        const duration = Math.max(1, Math.min(5000, Math.ceil(milliseconds)));
        try {
            let result;
            if (typeof actuator.playEffect === 'function') {
                result = actuator.playEffect('dual-rumble', {
                    duration,
                    startDelay: 0,
                    strongMagnitude: low,
                    weakMagnitude: high,
                });
            } else if (typeof actuator.pulse === 'function') {
                result = actuator.pulse(Math.max(low, high), duration);
            } else {
                return false;
            }
            actuators.set(deviceId, actuator);
            Promise.resolve(result).catch(() => {});
            return true;
        } catch {
            return false;
        }
    }

    function read(out) {
        if (!isFocused() || typeof navigatorSource.getGamepads !== 'function') {
            reset();
            return disconnected(out);
        }

        let devices;
        try {
            devices = navigatorSource.getGamepads();
        } catch {
            // Permissions Policy 等限制下继续保留鼠标、触摸和键盘操作。
            reset();
            return disconnected(out);
        }

        devicesForPair.length = 0;
        let pad = null;
        for (let i = 0; i < devices.length; i++) {
            const device = devices[i];
            if (!device?.connected || device.mapping !== 'standard') continue;
            devicesForPair.push(device);
            if (device.index === selectedIndex && device.id === selectedId) pad = device;
        }
        // Browser gamepad indices match their positions in getGamepads().
        for (const index of deviceIds.keys()) {
            const device = devices[index];
            if (!device?.connected || device.mapping !== 'standard' || device.id !== deviceIds.get(index).id) {
                stopVibration(deviceIds.get(index).value);
                deviceIds.delete(index);
            }
        }
        if (!pad) {
            pad = devicesForPair[0];
            if (!pad) {
                reset();
                return disconnected(out);
            }

            selectedIndex = pad.index;
            selectedId = pad.id;
        }
        generation = getDeviceId(pad);
        selectedPad = pad;
        return readPad(pad, generation, out);
    }

    function readFour() {
        read(frame[0]);
        let count = 1;
        for (let i = 0; i < devicesForPair.length && count < frame.length; i++) {
            const pad = devicesForPair[i];
            if (pad.index !== selectedIndex) readPad(pad, getDeviceId(pad), frame[count++]);
        }
        while (count < frame.length) disconnected(frame[count++]);
        return frame;
    }

    function readPair() {
        const first = read();
        const second = devicesForPair.find((pad) => pad.index !== selectedIndex);
        return [first, second ? readPad(second, getDeviceId(second)) : disconnected()];
    }

    function readPad(pad, deviceId, out = new Array(9)) {
        let buttons = 0;
        // standard 的 0/1 是下/右；Nintendo 素材前两格是右/下，X/Y 两格保持左/上。
        const entry = deviceIds.get(pad.index);
        const nintendo = entry.nintendo;
        for (let i = 0; i < buttonMapping.length; i++) {
            const [index, mask] = buttonMapping[i];
            const source = nintendo && index < 2 ? 1 - index : index;
            if (pad.buttons[source]?.pressed) buttons |= mask;
        }

        out[0] = deviceId;
        out[1] = buttons;
        out[2] = axis(pad.axes[0]);
        out[3] = -axis(pad.axes[1]);
        out[4] = trigger(pad.buttons[6]);
        out[5] = trigger(pad.buttons[7]);
        out[6] = axis(pad.axes[2]);
        out[7] = -axis(pad.axes[3]);
        out[8] = entry.type;
        return out;
    }

    return { read, readPair, readFour, reset, disconnect, vibrate, capabilities };
}

function axis(value) { return Number.isFinite(value) ? Math.max(-1, Math.min(1, value)) : 0; }
function trigger(button) {
    return Number.isFinite(button?.value) ? Math.max(0, Math.min(1, button.value)) : button?.pressed ? 1 : 0;
}

function isNintendoLayout(id) {
    if (typeof id !== 'string' || /xbox|xinput|NES Controller|HVC Controller|N64 Controller|GameCube/i.test(id))
        return false;
    // Chromium 的 VID/PID 与 Firefox 的前缀格式；不要只凭“无线手柄”猜布局。
    if (
        /vendor:\s*057e\s+product:\s*(2006|2007|2009|200e|2066|2067|2069)\b/i.test(id) ||
        /^0?57e-(2006|2007|2009|200e|2066|2067|2069)-/i.test(id)
    )
        return true;
    return /Nintendo Switch|Switch Pro|Joy-?Con/i.test(id) || /^Pro Controller(?:\s*\(|$)/i.test(id);
}

// 数值与 WindEngine.InputGamePadType 一致；未知或虚拟 Xbox 使用 Xbox 图标。
function classifyGamepad(id) {
    if (typeof id !== 'string' || /xbox|xinput/i.test(id)) return 0;
    const ids =
        /vendor:\s*([0-9a-f]{4})\s+product:\s*([0-9a-f]{4})/i.exec(id) ?? /^([0-9a-f]{4})-([0-9a-f]{4})-/i.exec(id);
    const vendor = ids ? parseInt(ids[1], 16) : 0;
    const product = ids ? parseInt(ids[2], 16) : 0;
    if (isNintendoLayout(id)) {
        if (/pair|combined/i.test(id) || (/\(L\)/i.test(id) && /\(R\)/i.test(id))) return 3;
        if ((vendor === 0x057e && [0x2006, 0x2067].includes(product)) || /\(L\)/i.test(id)) return 4;
        if ((vendor === 0x057e && [0x2007, 0x2066].includes(product)) || /\(R\)/i.test(id)) return 5;
        return 3;
    }
    if (vendor === 0x28de || /steam/i.test(id)) return 1;
    if (vendor === 0x054c || /playstation|dualshock|dualsense|PS[345]/i.test(id)) return 2;
    return 0;
}
