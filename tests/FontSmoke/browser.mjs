import http from 'node:http';
import { spawn } from 'node:child_process';
import { once } from 'node:events';
import { createReadStream, existsSync } from 'node:fs';
import { mkdtemp, rm, stat } from 'node:fs/promises';
import os from 'node:os';
import path from 'node:path';

const root = path.resolve(process.argv[2] ?? '');
if (!existsSync(path.join(root, '_framework/dotnet.js'))) throw Error('Pass the published WasmAppDir as an argument.');
const executable = process.env.WIND_BROWSER_BINARY || {
    win32: 'C:/Program Files/Google/Chrome/Application/chrome.exe',
    darwin: '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome',
    linux: '/usr/bin/google-chrome',
}[process.platform];
const types = { '.mjs': 'text/javascript', '.js': 'text/javascript', '.json': 'application/json', '.wasm': 'application/wasm' };
const report = Promise.withResolvers();
const server = http.createServer(async (req, res) => {
    try {
        const url = new URL(req.url, 'http://localhost');
        if (url.pathname === '/result' && req.method === 'POST') {
            let message = '';
            for await (const chunk of req) message += chunk;
            res.writeHead(204).end();
            if (message === 'PASS') report.resolve();
            else report.reject(Error(message));
            return;
        }
        if (url.pathname === '/') {
            res.writeHead(200, { 'Content-Type': 'text/html' }).end(`<!doctype html><body><script type="module">
                let message = 'PASS';
                try { await import('./main.mjs'); } catch (error) { message = error.stack || String(error); }
                await fetch('/result', { method: 'POST', body: message });
            </script>`);
            return;
        }
        const file = path.resolve(root, '.' + decodeURIComponent(url.pathname));
        if (!file.startsWith(root + path.sep) || !(await stat(file)).isFile()) throw Error();
        res.setHeader('Content-Type', types[path.extname(file)] || 'application/octet-stream');
        createReadStream(file).on('error', () => res.destroy()).pipe(res);
    } catch {
        res.writeHead(404).end();
    }
});
const profile = await mkdtemp(path.join(os.tmpdir(), 'wind-font-chrome-'));
server.listen(0, '127.0.0.1');
await once(server, 'listening');
const started = performance.now();
const browser = spawn(executable, [
    '--headless=new', '--enable-unsafe-swiftshader', '--disable-dev-shm-usage', '--no-first-run', '--no-sandbox',
    '--user-data-dir=' + profile, 'http://127.0.0.1:' + server.address().port,
], { windowsHide: true, stdio: 'ignore' });
const exited = once(browser, 'close');
// The WebAssembly smoke test runs the complete Unicode and shaping corpora.
const timeoutMs = 10 * 60_000;
const timeout = setTimeout(() => report.reject(Error(`Browser font tests exceeded ${timeoutMs / 1000} seconds.`)), timeoutMs);
try {
    await Promise.race([report.promise, exited.then(([code]) => { throw Error('Chrome exited early (' + code + ')'); })]);
    console.log('PASS managed font tests in browser WebAssembly.');
    console.log(`Browser font tests completed in ${((performance.now() - started) / 1000).toFixed(1)} seconds.`);
} finally {
    clearTimeout(timeout);
    browser.kill();
    server.closeAllConnections();
    server.close();
    await exited.catch(() => {});
    await rm(profile, { recursive: true, force: true, maxRetries: 5, retryDelay: 200 });
}
