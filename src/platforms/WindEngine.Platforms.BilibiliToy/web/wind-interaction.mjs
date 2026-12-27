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

        let cleanup = () => {};
        const finish = (status, result = '', bytes = noData) => {
            if (!dialogs.delete(dialog)) return;
            dialog.remove();
            cleanup();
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
            const link = document.createElement('a');
            heading.textContent = kind === 'save' ? 'Save file' : 'Open link';
            link.textContent = text;
            if (kind === 'save') {
                const blobUrl = URL.createObjectURL(new Blob([data], { type: 'application/octet-stream' }));
                link.href = blobUrl;
                link.download = text;
                cleanup = () => setTimeout(() => URL.revokeObjectURL(blobUrl), 1000);
            } else {
                link.href = text;
                link.target = '_blank';
                link.rel = 'noopener noreferrer';
            }
            link.style.overflowWrap = 'anywhere';
            // Wait for the anchor's default action to use the trusted click.
            link.addEventListener('click', () => setTimeout(() => finish(1), 0));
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
