self.addEventListener('notificationclick', event => {
    const data = event.notification.data;
    event.notification.close();
    if (!data || typeof data.payload !== 'string' || typeof data.url !== 'string') return;
    const target = new URL(data.url);
    if (target.origin !== self.location.origin) return;
    event.waitUntil((async () => {
        const windows = await self.clients.matchAll({ type: 'window', includeUncontrolled: true });
        for (const client of windows) {
            const url = new URL(client.url);
            if (url.origin === target.origin && url.pathname === target.pathname && url.search === target.search) {
                await client.focus();
                client.postMessage({ windNotification: data.windNotification, payload: data.payload });
                return;
            }
        }
        target.searchParams.set('wind-notification', data.payload);
        await self.clients.openWindow(target.href);
    })());
});
