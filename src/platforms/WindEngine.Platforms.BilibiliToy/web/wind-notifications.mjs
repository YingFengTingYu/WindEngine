import { optionalStorage } from './wind-storage.mjs';

// Browsers can delay timers in background tabs. A service worker can display and reopen
// a mobile notification, but it cannot keep a timer alive after the page closes.
export function createNotifications(key, activate) {
    const prefix = 'wind:' + key + ':';
    const timers = new Set();
    let registration;
    let generation = 0;
    const workers = optionalStorage(() => globalThis.navigator?.serviceWorker);
    const supported = () => Boolean(globalThis.isSecureContext && globalThis.Notification);
    function getWorker() {
        registration ??= workers.register(new URL('./wind-notification-worker.mjs', import.meta.url),
            { scope: new URL('./notification-events/', import.meta.url).href }).then(async reg => {
                const worker = reg.installing ?? reg.waiting;
                if (!reg.active && worker) await new Promise((resolve, reject) => {
                    function changed() {
                        if (worker.state !== 'activated' && worker.state !== 'redundant') return;
                        worker.removeEventListener('statechange', changed);
                        if (worker.state === 'activated') resolve(); else reject(new Error('Notification worker failed.'));
                    }
                    worker.addEventListener('statechange', changed);
                    changed();
                });
                return reg;
            }).catch(error => { registration = undefined; throw error; });
        return registration;
    }
    const onClick = event => {
        if (event.data?.windNotification === key && typeof event.data.payload === 'string')
            activate(event.data.payload);
    };
    function attach() {
        workers?.addEventListener('message', onClick);
        const url = new URL(location.href);
        const payload = url.searchParams.get('wind-notification');
        if (payload !== null) {
            url.searchParams.delete('wind-notification');
            history.replaceState(history.state, '', url);
            activate(payload);
        }
    }
    function reset() {
        generation++;
        for (const timer of timers) clearTimeout(timer);
        timers.clear();
    }
    async function show(item, epoch) {
        if (generation !== epoch || Notification.permission !== 'granted') return;
        const options = { body: item.body, tag: prefix + item.id, data: { windNotification: key, payload: item.payload, url: location.href } };
        if (workers) {
            try {
                const worker = await getWorker();
                if (generation !== epoch) return;
                if (worker.active) { await worker.showNotification(item.title, options); return; }
            } catch { registration = undefined; }
        }
        if (generation !== epoch) return;
        const notice = new Notification(item.title, options);
        notice.onclick = () => { window.focus(); activate(item.payload); notice.close(); };
    }
    function arm(item, epoch) {
        const remaining = item.due - Date.now();
        if (remaining <= 0) { void show(item, epoch).catch(() => {}); return; }
        const timer = setTimeout(() => { timers.delete(timer); arm(item, epoch); }, Math.min(remaining, 0x7fffffff));
        timers.add(timer);
    }
    return {
        supported, attach,
        async request() {
            if (!supported() || await Notification.requestPermission() !== 'granted') return 0;
            // Install on the foreground user action so it is ready for the first mobile alert.
            if (workers) void getWorker().catch(() => {});
            return 1;
        },
        replace(json) {
            const items = JSON.parse(json);
            reset();
            if (items.length && (!supported() || Notification.permission !== 'granted')) return false;
            for (const item of items) arm(item, generation);
            return true;
        },
        dispose() { reset(); workers?.removeEventListener('message', onClick); }
    };
}
