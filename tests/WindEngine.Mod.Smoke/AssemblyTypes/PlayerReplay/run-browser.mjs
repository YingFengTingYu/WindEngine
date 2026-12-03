import { spawn } from 'node:child_process';
import { createHash } from 'node:crypto';
import { createReadStream, existsSync } from 'node:fs';
import { mkdir, mkdtemp, readFile, rm, stat, writeFile } from 'node:fs/promises';
import http from 'node:http';
import os from 'node:os';
import path from 'node:path';

const [siteArg, bundleArg, outputArg] = process.argv.slice(2);
if (!siteArg || !bundleArg || !outputArg) throw Error('Usage: node run-browser.mjs <published site> <replay bundle> <output>');
const site = path.resolve(siteArg), bundle = path.resolve(bundleArg), output = path.resolve(outputArg);
const replay = ['browser.html', 'manifest.json', 'CSharpAwards.dll', 'negative.lua'];
const manifest = JSON.parse(await readFile(path.join(bundle, 'manifest.json'), 'utf8'));
const wasmRequest = '/runtime/wasm/bootsharp.wasm';
const wasm = await readFile(path.join(site, wasmRequest));
if (!wasm.subarray(0, 4).equals(Buffer.from([0, 97, 115, 109]))) throw Error('Published site is missing the WASM player.');
const playerSha256 = createHash('sha256').update(wasm).digest('hex').toUpperCase();
const binary = [process.env.WIND_BROWSER_BINARY, 'C:/Program Files/Google/Chrome/Application/chrome.exe',
    'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe', '/usr/bin/google-chrome', '/usr/bin/chromium']
    .find(file => file && existsSync(file));
if (!binary) throw Error('Set WIND_BROWSER_BINARY to a Chromium executable.');

await mkdir(output, { recursive: true });
let finish;
const reportPromise = new Promise(resolve => { finish = resolve; });
const fetched = new Set();
const types = { '.html': 'text/html', '.wasm': 'application/wasm', '.mjs': 'text/javascript', '.js': 'text/javascript', '.json': 'application/json' };
const server = http.createServer(async (req, res) => {
    try {
        const route = decodeURIComponent(new URL(req.url, 'http://localhost').pathname);
        if (route === '/replay/result' && req.method === 'POST') {
            let body = '';
            for await (const chunk of req) { body += chunk; if (body.length > 65536) throw Error('Replay result exceeds 64 KiB.'); }
            const report = JSON.parse(body);
            res.writeHead(204).end();
            finish(report);
            return;
        }
        if (req.method !== 'GET') return res.writeHead(405).end();

        let file;
        if (route.startsWith('/replay/')) {
            const name = route.slice('/replay/'.length);
            if (!replay.includes(name)) return res.writeHead(404).end();
            file = path.join(bundle, name);
        } else {
            file = path.resolve(site, '.' + route);
            if (!file.startsWith(site + path.sep)) return res.writeHead(404).end();
        }
        if (!(await stat(file)).isFile()) return res.writeHead(404).end();
        res.writeHead(200, {
            'Content-Type': types[path.extname(file)] ?? 'application/octet-stream',
            'Cross-Origin-Opener-Policy': 'same-origin', 'Cross-Origin-Embedder-Policy': 'require-corp', 'Cache-Control': 'no-store'
        });
        fetched.add(route);
        createReadStream(file).on('error', () => res.destroy()).pipe(res);
    } catch {
        res.writeHead(404).end();
    }
});

const profile = await mkdtemp(path.join(os.tmpdir(), 'wind-reflection-replay-'));
await new Promise((resolve, reject) => { server.once('error', reject); server.listen(0, '127.0.0.1', resolve); });
const browser = spawn(binary, ['--headless=new', '--no-first-run', '--no-default-browser-check', '--disable-background-networking',
    '--user-data-dir=' + profile, 'http://127.0.0.1:' + server.address().port + '/replay/browser.html?report'],
    { stdio: ['ignore', 'ignore', 'pipe'], windowsHide: true });
let stderr = '';
browser.stderr.on('data', chunk => { stderr = (stderr + chunk).slice(-8000); });
browser.once('error', error => finish({ error: error.message }));
const exited = new Promise(resolve => browser.once('close', code => { finish({ error: 'Chromium exited with code ' + code }); resolve(); }));
const timer = setTimeout(() => finish({ error: 'Browser replay timed out.' }), 60_000);
try {
    const report = await reportPromise;
    await writeFile(path.join(output, 'browser-wasm.json'), JSON.stringify({ target: 'browser-wasm', playerSha256, ...report }, null, 2) + '\n');
    if (!report.passed || report.guestSha256 !== manifest.guestSha256 ||
        ![wasmRequest, ...replay.map(name => '/replay/' + name)].every(route => fetched.has(route))) {
        throw Error(report.error ?? 'Browser did not replay the complete published player and staged guest.');
    }
    console.log('browser-wasm passed the positive game, reflection probes and default denial control.');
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
