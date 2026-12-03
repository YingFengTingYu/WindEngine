import { spawn } from 'node:child_process';
import { createHash } from 'node:crypto';
import { createReadStream, existsSync, mkdtempSync } from 'node:fs';
import { mkdir, readFile, rm, stat, writeFile } from 'node:fs/promises';
import http from 'node:http';
import os from 'node:os';
import path from 'node:path';

const site = path.resolve(import.meta.dirname, 'bin/Release/site');
const runtimeAsyncContracts = process.argv.includes('--runtime-async-contracts');
const delegateReplay = process.argv.includes('--delegate-replay');
const evidence = path.resolve(import.meta.dirname, '../../../artifacts',
    delegateReplay ? 'coin-game-delegates/browser' : runtimeAsyncContracts ? 'runtime-async-coingame/browser' : 'browser-mod-game');
const monoContracts = process.argv.includes('--mono-contracts');
const coreClrContracts = process.argv.includes('--coreclr-contracts');
const standaloneContracts = process.argv.includes('--standalone-contracts');
const browsers = [
    process.env.WIND_BROWSER_BINARY,
    'C:/Program Files/Google/Chrome/Application/chrome.exe',
    'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe',
    '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome',
    '/usr/bin/google-chrome', '/usr/bin/chromium', '/usr/bin/chromium-browser'
];
const browserPath = browsers.find(binary => binary && existsSync(binary));
if (!browserPath) throw Error('Set WIND_BROWSER_BINARY to a Chromium-based browser executable.');
if (!existsSync(path.join(site, 'runtime/index.mjs'))) throw Error('Publish the browser smoke test first.');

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
        const urlPath = decodeURIComponent(new URL(req.url, 'http://localhost').pathname);
        const file = path.resolve(site, '.' + (urlPath === '/' ? '/index.html' : urlPath));
        if (!file.startsWith(site + path.sep) || !(await stat(file)).isFile()) {
            res.writeHead(404).end();
            return;
        }
        const types = { '.html': 'text/html', '.wasm': 'application/wasm', '.mjs': 'text/javascript', '.js': 'text/javascript', '.json': 'application/json' };
        res.writeHead(200, {
            'Content-Type': types[path.extname(file)] || 'application/octet-stream',
            'Cross-Origin-Opener-Policy': 'same-origin', 'Cross-Origin-Embedder-Policy': 'require-corp',
            'Cache-Control': 'no-store'
        });
        fetched.add(urlPath);
        createReadStream(file).on('error', () => res.destroy()).pipe(res);
    } catch {
        res.writeHead(404).end();
    }
});
await new Promise((resolve, reject) => {
    server.once('error', reject);
    server.listen(0, '127.0.0.1', resolve);
});
const profile = mkdtempSync(path.join(os.tmpdir(), 'wind-web-mods-'));
const query = new URLSearchParams();
if (monoContracts) query.set('mono', '1');
if (coreClrContracts) query.set('coreclr', '1');
if (standaloneContracts) query.set('standalone', '1');
if (runtimeAsyncContracts) query.set('runtime-async', '1');
if (delegateReplay) query.set('delegate-replay', '1');
const browser = spawn(browserPath, ['--headless=new', '--no-first-run', '--no-default-browser-check',
    '--user-data-dir=' + profile, 'http://127.0.0.1:' + server.address().port + '/?' + query], { stdio: ['ignore', 'ignore', 'pipe'], windowsHide: true });
let stderr = '';
browser.stderr.on('data', chunk => { stderr = (stderr + chunk).slice(-2000); });
browser.once('error', error => receive({ passed: false, log: error.message }));
const exited = new Promise(resolve => browser.once('close', resolve));
exited.then(code => receive({ passed: false, log: 'Browser exited with code ' + code }));
const timer = setTimeout(() => receive({ passed: false, log: 'Timed out waiting for the WebAssembly test.' }), 180_000);
try {
    const report = await result;
    if (runtimeAsyncContracts || delegateReplay) {
        await mkdir(evidence, { recursive: true });
        await writeFile(path.join(evidence, 'browser.log'), report.log);
    }
    if (!report.passed && !report.runtimeAsync && !report.delegateReplay) throw Error(report.log + '\n' + stderr);
    for (const name of ['bonus.lua', 'double.js', 'CSharpAwards.dll', 'MathNet.Numerics.dll', 'VisualBasicAwards.dll',
        'game/bonus.lua', 'game/bonus-v2.lua', 'game/round.js', 'game/ungranted.js',
        'NativeImports.dll', 'VmSemantics.dll', 'clr-results.json', 'CoreTests.dll', 'Common.dll', 'leanclr-cases.json']) {
        if (!fetched.has('/mods/' + name)) throw Error('Missing HTTP request for ' + name);
    }
    if (![...fetched].some(url => url.endsWith('.wasm'))) throw Error('Browser did not fetch WebAssembly.');
    if (!fetched.has('/wind/wind-assets/engine.catalog')) throw Error('Missing WindEngine asset catalog HTTP request.');
    if (monoContracts) {
        for (const name of ['Common.dll', 'CoreTests.dll', 'CorlibTests.dll', 'GcTests.dll', 'cases.tsv'])
            if (!fetched.has('/mods/mono/' + name)) throw Error('Missing external Mono contract request: ' + name);
    }
    if (standaloneContracts) {
        for (const name of ['cases.tsv', 'ReflectionMetadataTests.dll', 'StructMarshalTests.dll', 'AssemblyStreamTests.dll', 'StreamFixture.dll'])
            if (!fetched.has('/mods/standalone/' + name)) throw Error('Missing standalone contract request: ' + name);
    }
    if (coreClrContracts) {
        for (const name of ['ManagedNet10.GcContracts.dll', 'ManagedNet10.Smoke.dll', 'ManagedNet10.NkgSmoke.dll', 'cases.tsv',
            'odin.sha256', 'NKGGameFramework.dll', 'OdinSerializer.dll', 'UniTask.dll', 'NKGGameFramework.Sampler.dll',
            'NKGGameFramework.Hosting.dll', 'NKGGameFramework.Diagnostics.dll'])
            if (!fetched.has('/mods/coreclr/' + name)) throw Error('Missing external .NET 10 contract request: ' + name);
    }
    await mkdir(evidence, { recursive: true });
    const image = await saveFrames('frames.png', report.coinGameFrames);
    if (delegateReplay) {
        const replay = report.delegateReplay;
        const runtimeUrl = '/runtime/wasm/bootsharp.wasm';
        if (!replay || !fetched.has(runtimeUrl) || !fetched.has('/mods/delegates/manifest.json') ||
            !fetched.has('/delegate-replay.mjs')) {
            throw Error('Missing browser NativeAOT delegate replay evidence.');
        }
        for (const file of ['Adapter.dll', 'FrameworkMap.dll', 'expected.txt', 'net10.0/CSharpAwards.dll', 'net11.0/CSharpAwards.dll']) {
            if (!replay.verifiedFiles[file] || !fetched.has('/mods/delegates/' + file)) {
                throw Error('Missing verified delegate replay HTTP request: ' + file);
            }
        }
        const wasm = await readFile(path.join(site, runtimeUrl.slice(1)));
        replay.wasmSha256 = createHash('sha256').update(wasm).digest('hex').toUpperCase();
        replay.httpRequests = [...fetched].sort();
        replay.original.canvasFile = path.basename(image);
        for (const order of replay.replays) {
            const filename = 'frames-' + order.order + '.png';
            await saveFrames(filename, order.png);
            delete order.png;
            order.canvasFile = filename;
        }
        await writeFile(path.join(evidence, 'comparison.json'), JSON.stringify(replay, null, 2) + '\n');
        if (!replay.passed || replay.frameworkMap.caseCount !== 20 || replay.frameworkMap.observationCount !== 230 ||
            replay.replays.map(order => order.order).join(',') !== 'net10.0-to-net11.0,net11.0-to-net10.0') {
            throw Error('Incomplete browser delegate comparisons. See ' + path.join(evidence, 'comparison.json'));
        }
    }
    if (runtimeAsyncContracts) {
        const replay = report.runtimeAsync;
        const runtimeUrl = '/runtime/wasm/bootsharp.wasm';
        if (!replay || !fetched.has(runtimeUrl) || !fetched.has('/mods/runtime-async/manifest.json')) {
            throw Error('Missing browser NativeAOT runtime async evidence.');
        }
        for (const file of Object.keys(replay.verifiedFiles)) {
            if (!fetched.has('/mods/runtime-async/' + file)) throw Error('Missing runtime async replay HTTP request: ' + file);
        }
        const wasm = await readFile(path.join(site, runtimeUrl.slice(1)));
        replay.wasmSha256 = createHash('sha256').update(wasm).digest('hex').toUpperCase();
        replay.httpRequests = [...fetched].sort();
        for (const frame of replay.frameModes) {
            const filename = 'frames-runtime-async-' + frame.mode + '.png';
            await saveFrames(filename, frame.png);
            delete frame.png;
            frame.canvasFile = filename;
        }
        await writeFile(path.join(evidence, 'results.json'), JSON.stringify(replay, null, 2) + '\n');
        if (!report.passed ||
            !replay.runtimeContracts.includes('PASS 14 runtime async cases matched desktop CLR 11.') ||
            !replay.frameworkReplay.includes('PASS gameplay-net10.0: 5 cases matched the CLR.') ||
            !replay.frameworkReplay.includes('PASS gameplay-net11.0: 5 cases matched the CLR.') ||
            !replay.bclReplay.includes('PASS net11-ordinal-casing: 320 cases matched the CLR.') ||
            replay.frameModes.map(frame => frame.mode).join(',') !== 'off,on' ||
            replay.frameModes.some(frame => frame.observations.length !== 22)) {
            throw Error('Incomplete browser runtime async comparisons. See ' + path.join(evidence, 'browser.log'));
        }
    }
    console.log(report.log.trim());
    console.log('WindEngine CoinGame frame evidence: ' + image);
} finally {
    clearTimeout(timer);
    server.close();
    server.closeAllConnections();
    browser.kill();
    await exited;
    await rm(profile, { recursive: true, force: true, maxRetries: 6, retryDelay: 250 });
}

async function saveFrames(name, base64) {
    const frames = Buffer.from(base64, 'base64');
    if (frames.subarray(0, 8).toString('hex') !== '89504e470d0a1a0a') throw Error('Missing browser canvas PNG: ' + name);
    const file = path.join(evidence, name);
    await writeFile(file, frames);
    return file;
}
