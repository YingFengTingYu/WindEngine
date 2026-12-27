import { toyClient } from './wind-toy.mjs';

// Toy permits in-app navigation only. Unknown links never fall back to a new window.
export function toyDestination(url) {
    let uri;
    try { uri = new URL(url); } catch { return null; }
    const { protocol, hostname, pathname, port, username, password } = uri;
    if (port || username || password || (protocol !== 'https:' && protocol !== 'http:')) return null;
    const routes = [
        ['www.bilibili.com', /^\/video\/(BV[0-9A-Za-z]+)\/?$/, 'video'],
        ['www.bilibili.com', /^\/opus\/(\d+)\/?$/, 'opus'],
        ['www.bilibili.com', /^\/audio\/au(\d+)\/?$/, 'audio'],
        ['space.bilibili.com', /^\/(\d+)\/?$/, 'space'],
        ['live.bilibili.com', /^\/(\d+)\/?$/, 'live'],
        ['www.bilibili.com', /^\/read\/cv(\d+)\/?$/, 'article'],
        ['t.bilibili.com', /^\/(\d+)\/?$/, 'dynamic'],
        ['www.bilibili.com', /^\/bangumi\/play\/((?:ss|ep)\d+)\/?$/, 'pgc'],
    ];
    for (const [host, pattern, type] of routes) {
        const match = hostname === host && pattern.exec(pathname);
        if (match) return { type, id: match[1] };
    }
    return null;
}

export function createBrowserInteraction(complete, writeClipboard) {
    const dialogs = new Map();
    const noData = new Uint8Array(0);

    function begin(id, kind, text, details, data) {
        if (kind === 'clipboard') {
            writeClipboard(text).then(accepted => complete(id, accepted ? 1 : 0, '', noData));
            return;
        }
        if (kind === 'clipboard-read') {
            Promise.resolve().then(() => {
                if (!navigator.clipboard?.readText) throw new Error('System clipboard unavailable');
                return navigator.clipboard.readText();
            }).then(value => complete(id, 1, value, noData), () => complete(id, 0, '', noData));
            return;
        }
        const dialog = document.createElement('dialog');
        const heading = document.createElement('h2');
        const close = document.createElement('button');
        close.type = 'button';
        close.textContent = kind === 'error' ? 'OK' : 'Cancel';
        dialog.append(heading);
        dialog.style.maxWidth = 'min(30rem, 90vw)';
        dialog.setAttribute('aria-label', kind === 'error' ? text : 'Game system dialog');

        const finish = (status, result = '', bytes = noData) => {
            if (!dialogs.delete(dialog)) return;
            dialog.remove();
            complete(id, status, result, bytes);
        };
        close.addEventListener('click', () => finish(kind === 'error' ? 1 : 0));
        dialog.addEventListener('cancel', event => {
            event.preventDefault();
            finish(kind === 'error' ? 1 : 0);
        });

        if (kind === 'pick') {
            heading.textContent = 'Choose a file';
            const input = document.createElement('input');
            input.type = 'file';
            input.setAttribute('aria-label', 'Choose a file');
            input.addEventListener('cancel', () => finish(0));
            input.addEventListener('change', async () => {
                const file = input.files[0];
                if (!file) { finish(0); return; }
                input.disabled = true;
                try { finish(1, file.name, new Uint8Array(await file.arrayBuffer())); }
                catch (error) { finish(-1, String(error)); }
            });
            dialog.append(input);
        } else if (kind === 'save' || kind === 'url') {
            const target = kind === 'url' ? toyDestination(text) : null;
            const type = /\.(png|jpg|jpeg|gif|webp)$/i.test(text) ? 'image' :
                /\.(webm|mp4|mov)$/i.test(text) ? 'video' : null;
            if (kind === 'url' ? !target : !type) {
                complete(id, -1, 'Unsupported Toy destination or file type.', noData);
                return;
            }
            const link = document.createElement('button');
            heading.textContent = kind === 'save' ? '保存到相册' : '站内跳转';
            link.textContent = text;
            link.style.overflowWrap = 'anywhere';
            link.type = 'button';
            const blob = kind === 'save' ? new Blob([data]) : null;
            link.addEventListener('click', async () => {
                link.disabled = true;
                try {
                    if (target) await toyClient.navigate(target.type, target.id);
                    else await toyClient.saveMediaToAlbum({ type, fileName: text, blob });
                    finish(1);
                } catch (error) { finish(-1, String(error)); }
            });
            dialog.append(link);
        } else if (kind === 'error') {
            heading.textContent = text;
            const description = document.createElement('pre');
            description.textContent = details;
            description.style.whiteSpace = 'pre-wrap';
            description.style.overflowWrap = 'anywhere';
            dialog.append(description);
        } else {
            complete(id, -1, 'Unknown system dialog.', noData);
            return;
        }
        dialog.append(document.createElement('hr'), close);
        dialogs.set(dialog, () => finish(0));
        const parent = document.fullscreenElement ?? document.body;
        parent.append(dialog);
        try { dialog.showModal(); }
        catch (error) { finish(-1, String(error)); }
        dialog.addEventListener('close', () => finish(0), { once: true });
    }

    return { begin, dispose: () => { for (const close of dialogs.values()) close(); } };
}
