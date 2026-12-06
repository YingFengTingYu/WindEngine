const startup = document.querySelector('#startup');
const readDemoId = () => location.hash.slice(1);

try {
    const { startBrowserGame } = await import('./wind/wind-start.mjs');
    await startBrowserGame({
        configure({ bindings }) {
            const gallery = bindings.GalleryBrowser;
            gallery.readDemoId = readDemoId;
            gallery.writeDemoId = (id) => {
                if (readDemoId() !== id) history.pushState(null, '', `#${id}`);
            };
            const onAddressChanged = () => gallery.addressChanged(readDemoId());
            window.addEventListener('hashchange', onAddressChanged);
            return () => window.removeEventListener('hashchange', onAddressChanged);
        },
    });
    startup.hidden = true;
} catch (error) {
    startup.textContent = `无法启动 WebAssembly：${error.message ?? error}`;
    console.error(error);
}
