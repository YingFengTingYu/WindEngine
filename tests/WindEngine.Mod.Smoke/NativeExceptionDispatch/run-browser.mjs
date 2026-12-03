import { spawn } from 'node:child_process';
import { createHash } from 'node:crypto';
import { createReadStream, existsSync } from 'node:fs';
import { mkdtemp, readFile, rm, stat, writeFile } from 'node:fs/promises';
import http from 'node:http';
import os from 'node:os';
import path from 'node:path';

const [site, output, guest, expectedWasmHash] = process.argv.slice(2);
const wasmRequest = '/runtime/wasm/bootsharp.wasm';
const guestRequest = '/mods/CSharpAwards.dll';
const sha256 = async file => createHash('sha256').update(await readFile(file)).digest('hex').toUpperCase();
const playerSha256 = await sha256(path.resolve(site, '.' + wasmRequest));
const guestSha256 = await sha256(guest);
if (expectedWasmHash && playerSha256 !== expectedWasmHash.toUpperCase()) {
    throw Error('WASM player differs from the recorded publish.');
}

const browserPath = [
    process.env.WIND_BROWSER_BINARY,
    'C:/Program Files/Google/Chrome/Application/chrome.exe',
    'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe',
    '/usr/bin/google-chrome', '/usr/bin/chromium'
].find(binary => binary && existsSync(binary));
if (!browserPath) throw Error('Set WIND_BROWSER_BINARY to a Chromium-based browser executable.');

let receive;
const result = new Promise(resolve => { receive = resolve; });
const fetched = new Set();
const server = http.createServer(async (req, res) => {
    try {
        if (req.method === 'POST' && req.url === '/result') {
            let body = '';
            for await (const chunk of req) body += chunk;
            const report = JSON.parse(body);
            res.writeHead(204).end();
            receive(report);
            return;
        }
        const requested = decodeURIComponent(new URL(req.url, 'http://localhost').pathname);
        let file;
        if (requested === '/') file = path.join(import.meta.dirname, 'browser-probe.html');
        else if (requested === '/negative.lua') file = path.join(import.meta.dirname, 'negative.lua');
        else if (requested === guestRequest) file = guest;
        else {
            file = path.resolve(site, '.' + requested);
            if (!file.startsWith(site + path.sep)) throw Error('Invalid site path.');
        }
        if (!(await stat(file)).isFile()) throw Error('Invalid file.');
        const types = { '.html': 'text/html', '.wasm': 'application/wasm', '.mjs': 'text/javascript', '.js': 'text/javascript' };
        res.writeHead(200, {
            'Content-Type': types[path.extname(file)] || 'application/octet-stream',
            'Cross-Origin-Opener-Policy': 'same-origin', 'Cross-Origin-Embedder-Policy': 'require-corp',
            'Cache-Control': 'no-store'
        });
        fetched.add(requested);
        createReadStream(file).on('error', () => res.destroy()).pipe(res);
    } catch {
        res.writeHead(404).end();
    }
});
const profile = await mkdtemp(path.join(os.tmpdir(), 'wind-native-exceptions-'));
await new Promise((resolve, reject) => {
    server.once('error', reject);
    server.listen(0, '127.0.0.1', resolve);
});
const browser = spawn(browserPath, ['--headless=new', '--no-first-run', '--no-default-browser-check',
    '--user-data-dir=' + profile, 'http://127.0.0.1:' + server.address().port + '/'],
    { stdio: ['ignore', 'ignore', 'pipe'], windowsHide: true });
let stderr = '';
browser.stderr.on('data', chunk => { stderr = (stderr + chunk).slice(-8000); });
browser.once('error', error => receive({ error: error.message }));
const exited = new Promise(resolve => browser.once('close', resolve));
exited.then(code => receive({ error: 'Browser exited with code ' + code }));
const timer = setTimeout(() => receive({ error: 'Timed out waiting for the browser.' }), 60_000);
try {
    const report = await result;
    const { positive, positiveFrames, negative, negativeFrames } = report;
    const diagnostic = [negative, report.negativeDiagnostic, ...(report.consoleErrors ?? [])].filter(Boolean).join('\n');
    await writeFile(path.join(output, 'browser-wasm.positive.log'), positive ?? '');
    await writeFile(path.join(output, 'browser-wasm.negative.log'), diagnostic + '\n');
    if (report.error) throw Error(report.error);
    if (![wasmRequest, guestRequest, '/negative.lua'].every(file => fetched.has(file)) ||
        report.guestSha256 !== guestSha256) throw Error('Browser did not run both published player and matching guest.');
    if (!positive?.includes('PASS WindEngine player Mod game loop') || positiveFrames.length !== 11) {
        throw Error('Positive browser run did not present all game frames.');
    }
    if (!negative || report.unexpected || negativeFrames.length !== 5 || negativeFrames.at(-1) !== '+ C# DLL' ||
        !diagnostic.includes('NATIVE_EXCEPTION_DISPATCH_ASSERTION NEGATIVE_CONTROL') ||
        !diagnostic.includes('Expected:\nfilter=Reset') || !diagnostic.includes('Actual:\nfilter=Explode,Test') ||
        !diagnostic.includes('task=Explode,TaskTrace,ReadFault/True')) {
        throw Error('Browser did not report the intended negative assertion.');
    }
    await writeFile(path.join(output, 'browser-wasm.json'), JSON.stringify({
        target: 'browser-wasm', browser: report.browser, playerSha256, guestSha256,
        frames: positiveFrames.length, negativeFrames: negativeFrames.length
    }, null, 2) + '\n');
    console.log('browser-wasm passed the callback and negative control (11 game frames).');
} catch (error) {
    await writeFile(path.join(output, 'browser-wasm.error.log'), error.stack + '\n' + stderr);
    throw error;
} finally {
    clearTimeout(timer);
    server.close();
    server.closeAllConnections();
    browser.kill();
    await exited;
    await rm(profile, { recursive: true, force: true, maxRetries: 6, retryDelay: 250 });
}
