import http from 'node:http';
import fs from 'node:fs';
import path from 'node:path';
import { spawn } from 'node:child_process';
const root = path.resolve(import.meta.dirname, '../..');
const browserPath =
    process.env.WIND_BROWSER_BINARY ||
    (process.platform === 'win32'
        ? 'C:/Program Files/Google/Chrome/Application/chrome.exe'
        : process.platform === 'darwin'
          ? '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome'
          : '/usr/bin/google-chrome');
const backends = process.argv.slice(2).length ? process.argv.slice(2) : ['webgl', 'webgpu', 'auto', 'auto-device', 'auto-canvas'];
const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));
const server = http.createServer((request, response) => {
    let pathname = decodeURIComponent(new URL(request.url, 'http://localhost').pathname);
    if (process.env.WIND_BROWSER_CONFIGURATION === 'Debug') pathname = pathname.replace('/bin/Release/site/', '/bin/Debug/site/');
    const filename = path.resolve(root, '.' + pathname);
    if (!filename.startsWith(path.resolve(root) + path.sep) || !fs.existsSync(filename)) {
        response.writeHead(404).end();
        return;
    }
    const types = {
        '.html': 'text/html',
        '.mjs': 'text/javascript',
        '.js': 'text/javascript',
        '.wasm': 'application/wasm',
        '.json': 'application/json',
    };
    response.setHeader('Content-Type', types[path.extname(filename)] || 'application/octet-stream');
    response.setHeader('Cross-Origin-Opener-Policy', 'same-origin');
    response.setHeader('Cross-Origin-Embedder-Policy', 'require-corp');
    fs.createReadStream(filename).pipe(response);
});
if (!fs.existsSync(browserPath)) throw Error('Set WIND_BROWSER_BINARY to a Chrome executable.');
await new Promise((resolve) => server.listen(18765, '127.0.0.1', resolve));
const browser = spawn(
    browserPath,
    [
        '--headless=new',
        '--no-first-run',
        '--remote-debugging-port=18766',
        '--remote-debugging-address=127.0.0.1',
        '--user-data-dir=' + root + '/artifacts/apploop-chrome',
        '--enable-unsafe-webgpu',
        ...(process.platform === 'win32' ? ['--use-angle=d3d11'] : []),
        '--ignore-gpu-blocklist',
        'about:blank',
    ],
    { windowsHide: true, stdio: 'ignore' },
);
class Cdp {
    constructor(ws) {
        this.ws = ws;
        this.next = 1;
        this.calls = new Map();
        this.errors = [];
        ws.addEventListener('message', (event) => {
            const message = JSON.parse(event.data);
            if (message.id) {
                const pair = this.calls.get(message.id);
                this.calls.delete(message.id);
                if (message.error) pair[1](Error(JSON.stringify(message.error)));
                else pair[0](message.result);
            }
            if (message.method === 'Runtime.exceptionThrown')
                this.errors.push(
                    message.params.exceptionDetails.exception?.description || message.params.exceptionDetails.text,
                );
        });
    }
    async send(method, params = {}) {
        const id = this.next++;
        return await new Promise((resolve, reject) => {
            this.calls.set(id, [resolve, reject]);
            this.ws.send(JSON.stringify({ id, method, params }));
        });
    }
}
try {
    let tabs;
    for (let attempt = 0; attempt < 100; attempt++) {
        try {
            tabs = await (await fetch('http://127.0.0.1:18766/json')).json();
            break;
        } catch {
            await sleep(100);
        }
    }
    if (!tabs) throw Error('Chrome did not start.');
    const ws = new WebSocket(tabs.find((tab) => tab.type === 'page').webSocketDebuggerUrl);
    await new Promise((resolve) => ws.addEventListener('open', resolve, { once: true }));
    const cdp = new Cdp(ws);
    await cdp.send('Runtime.enable');
    await cdp.send('Page.enable');
    for (const backend of backends) {
        cdp.errors.length = 0;
        const auto = backend.startsWith('auto');
        const page = auto ? 'graphics-start.html?scenario' : 'app-loop.html?backend';
        await cdp.send('Page.navigate', {
            url: `http://127.0.0.1:18765/tests/Browser/${page}=${backend}`,
        });
        let state;
        for (let attempt = 0; attempt < 120; attempt++) {
            await sleep(500);
            const result = await cdp.send('Runtime.evaluate', {
                expression: 'JSON.stringify(window.windTestState)',
                returnByValue: true,
            });
            if (result.result.value) state = JSON.parse(result.result.value);
            if (state?.done || state?.error) break;
        }
        if (!state?.done || state.error || cdp.errors.length)
            throw Error(JSON.stringify({ backend, state, errors: cdp.errors }));
        console.log(
            'PASS ' +
                backend +
                (auto ? ' startup and teardown. ' : ' WASM await/GPU upload without RAF, coalesced wake, render and teardown. ') +
                JSON.stringify(state),
        );
    }
    await cdp.send('Browser.close');
    ws.close();
} finally {
    browser.kill();
    server.close();
}
