import { spawn } from 'node:child_process';
import { createHash, randomUUID } from 'node:crypto';
import { createReadStream, existsSync } from 'node:fs';
import { appendFileSync, mkdtempSync, readFileSync, writeFileSync } from 'node:fs';
import { rm, stat } from 'node:fs/promises';
import http from 'node:http';
import os from 'node:os';
import path from 'node:path';

const [siteArg, outArg, sizeArg, workerArg, retryJournal] = process.argv.slice(2);
const site = path.resolve(siteArg), output = path.resolve(outArg);
const size = Number(sizeArg), workers = Number(workerArg);
if (!Number.isInteger(size) || size < 1 || size > 128 || !Number.isInteger(workers) || workers < 1 || workers > 8)
    throw Error('Batch size must be 1–128 and workers must be 1–8.');
const binary = [process.env.WIND_BROWSER_BINARY, 'C:/Program Files/Google/Chrome/Application/chrome.exe',
    'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe', '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome',
    '/usr/bin/google-chrome', '/usr/bin/chromium', '/usr/bin/chromium-browser'].find(p => p && existsSync(p));
if (!binary) throw Error('Set WIND_BROWSER_BINARY to a Chromium executable.');
const inputs = JSON.parse(readFileSync(path.join(output, 'inputs.json')));
let cases = Object.entries(JSON.parse(readFileSync(path.join(output, 'adapters.json'))));
if (retryJournal) {
    const differences = new Set(readFileSync(retryJournal, 'utf8').trim().split('\n').filter(Boolean)
        .map(line => JSON.parse(line)).filter(row => row.status !== 'passed').map(row => row.name));
    cases = cases.filter(([name]) => differences.has(name));
    if (cases.length !== differences.size) throw Error('The retry journal includes methods outside this desktop snapshot.');
}
const journal = path.join(output, 'cases.jsonl'), identityFile = path.join(output, 'replay.json');
const key = createHash('sha256').update(JSON.stringify([inputs.hashes, inputs.sdk, cases.map(([name]) => name)])).digest('hex');
if (existsSync(identityFile) && JSON.parse(readFileSync(identityFile)).key !== key)
    throw Error('The output contains a different replay. Select another output directory.');
if (existsSync(journal) && !existsSync(identityFile)) throw Error('Found a journal without replay identity.');
writeFileSync(identityFile, JSON.stringify({ key, binary, size, workers, ...inputs }, null, 2));
const results = new Map();
if (existsSync(journal)) {
    for (const line of readFileSync(journal, 'utf8').trim().split('\n').filter(Boolean)) {
        const row = JSON.parse(line);
        results.set(row.name, row);
    }
}
const pending = cases.filter(([name]) => !results.has(name));
const live = new Map();
function record(row) {
    if (results.has(row.name)) throw Error('Repeated result: ' + row.name);
    appendFileSync(journal, JSON.stringify(row) + '\n');
    results.set(row.name, row);
    if (results.size % 100 === 0 || row.status !== 'passed')
        console.log(results.size + '/' + cases.length + ' ' + row.status + ' ' + row.name);
}
const types = { '.html': 'text/html', '.wasm': 'application/wasm', '.js': 'text/javascript', '.mjs': 'text/javascript', '.json': 'application/json' };
const server = http.createServer(async (req, res) => {
    try {
        const url = new URL(req.url, 'http://localhost'), route = url.pathname;
        const headers = { 'Cross-Origin-Opener-Policy': 'same-origin', 'Cross-Origin-Embedder-Policy': 'require-corp' };
        if (route.startsWith('/batch/') || route.startsWith('/event/')) {
            const job = live.get(route.split('/')[2]);
            if (!job) return res.writeHead(404).end();
            if (req.method === 'GET' && route.startsWith('/batch/'))
                return res.writeHead(200, { ...headers, 'Content-Type': 'application/json' }).end(JSON.stringify(job.items));
            if (req.method !== 'POST' || !route.startsWith('/event/')) return res.writeHead(405).end();
            let body = '';
            for await (const chunk of req) { body += chunk; if (body.length > 65536) throw Error('Event too large.'); }
            const event = JSON.parse(body);
            if (event.type === 'start') {
                if (job.active || event.name !== job.items[job.completed]?.[0]) throw Error('Unexpected starting method.');
                job.active = event.name;
                job.touch(30000);
            } else if (event.type === 'case') {
                const item = job.items[job.completed]?.[1];
                const expectedDefault = item?.profile === 'default' && item.setting !== '-' &&
                    event.status === 'expected-default' && typeof event.diagnostic === 'string' && event.diagnostic.length;
                if (event.name !== job.active || (!expectedDefault && !['passed', 'browser-failed'].includes(event.status))) throw Error('Unexpected result.');
                record({ name: event.name, status: event.status, ms: event.ms, diagnostic: event.diagnostic, playerVersion: event.playerVersion });
                job.active = null;
                job.completed++;
                job.touch(30000);
            } else if (event.type === 'done' || event.type === 'fatal') {
                res.writeHead(204).end();
                job.finish(event.diagnostic ?? null);
                return;
            } else throw Error('Unknown event.');
            return res.writeHead(204).end();
        }
        let file;
        if (route === '/replay.html') file = path.join(import.meta.dirname, 'replay.html');
        else if (route === '/invoke.mjs') file = path.join(import.meta.dirname, 'invoke.mjs');
        else if (route === '/input/CoreTests.dll' || route === '/input/Common.dll') file = path.join(output, path.basename(route));
        else if (route.startsWith('/runtime/')) {
            file = path.resolve(site, '.' + decodeURIComponent(route));
            if (!file.startsWith(path.join(site, 'runtime') + path.sep)) return res.writeHead(404).end();
        } else return res.writeHead(404).end();
        if (!(await stat(file)).isFile()) return res.writeHead(404).end();
        res.writeHead(200, { ...headers, 'Content-Type': types[path.extname(file)] ?? 'application/octet-stream' });
        createReadStream(file).on('error', () => res.destroy()).pipe(res);
    } catch (error) { res.writeHead(400).end(String(error)); }
});
await new Promise((resolve, reject) => { server.once('error', reject); server.listen(0, '127.0.0.1', resolve); });
let stopped = false;
async function worker() {
    let restarts = 0;
    while (pending.length && !stopped) {
        const items = pending.splice(0, size);
        const id = randomUUID(), profile = mkdtempSync(path.join(os.tmpdir(), 'wind-coretests-'));
        let finish, timer;
        const report = new Promise(resolve => { finish = resolve; });
        const job = { items, active: null, completed: 0, finish, touch(ms) {
            clearTimeout(timer);
            timer = setTimeout(() => finish('Chromium timed out during ' + (job.active ?? 'startup')), ms);
        }};
        live.set(id, job);
        const browser = spawn(binary, ['--headless=new', '--disable-background-networking', '--no-first-run',
            '--no-default-browser-check', '--user-data-dir=' + profile,
            'http://127.0.0.1:' + server.address().port + '/replay.html?job=' + id],
            { stdio: ['ignore', 'ignore', 'pipe'], windowsHide: true });
        let stderr = '';
        browser.stderr.on('data', chunk => { stderr = (stderr + chunk).slice(-1500); });
        browser.once('error', error => finish(error.message));
        const exited = new Promise(resolve => browser.once('close', code => { finish('Chromium exit ' + code); resolve(); }));
        job.touch(90000);
        try {
            const error = await report;
            if (job.active) {
                record({ name: job.active, status: 'browser-aborted', diagnostic: [error, stderr].filter(Boolean).join('\n') });
                job.completed++;
            }
            if (job.completed === 0 && ++restarts > 2) {
                stopped = true;
                throw Error('Chromium repeatedly failed to boot: ' + error + '\n' + stderr);
            }
            if (job.completed > 0) restarts = 0;
            pending.unshift(...items.slice(job.completed));
        } finally {
            live.delete(id);
            clearTimeout(timer);
            browser.kill();
            await exited;
            await rm(profile, { recursive: true, force: true, maxRetries: 8, retryDelay: 150 });
        }
    }
}
try {
    const work = await Promise.allSettled(Array.from({ length: workers }, () => worker()));
    const counts = {};
    for (const row of results.values()) counts[row.status] = (counts[row.status] ?? 0) + 1;
    const summary = { ...inputs, binary, expected: cases.length, completed: results.size, counts };
    writeFileSync(path.join(output, 'summary.json'), JSON.stringify(summary, null, 2));
    console.log(JSON.stringify(summary, null, 2));
    for (const result of work) if (result.status === 'rejected') throw result.reason;
    if (results.size !== cases.length || (counts.passed ?? 0) + (counts['expected-default'] ?? 0) !== cases.length) process.exitCode = 1;
} finally {
    server.close();
    server.closeAllConnections();
}
