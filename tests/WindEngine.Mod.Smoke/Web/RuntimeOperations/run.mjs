import { spawn } from 'node:child_process';
import { createHash } from 'node:crypto';
import { createReadStream, existsSync } from 'node:fs';
import { mkdir, mkdtemp, readFile, rm, stat, writeFile } from 'node:fs/promises';
import http from 'node:http';
import os from 'node:os';
import path from 'node:path';

const [siteArg, bundleArg, outputArg, version, mode = 'verify'] = process.argv.slice(2);
if (!siteArg || !bundleArg || !outputArg || !version || !['verify', 'baseline'].includes(mode)) {
    throw Error('Usage: node run.mjs <published site> <bundle> <results> <sdk version> [baseline]');
}
const site = path.resolve(siteArg), bundle = path.resolve(bundleArg), output = path.resolve(outputArg);
const archive = path.resolve(import.meta.dirname, '../../../../artifacts/packages', 'WindEngine.Mod.DotNet.' + version + '.nupkg');
const wasmPath = '/runtime/wasm/bootsharp.wasm';
const wasm = await readFile(path.join(site, wasmPath));
if (!wasm.subarray(0, 8).equals(Buffer.from([0, 97, 115, 109, 1, 0, 0, 0]))) throw Error('Invalid WASM player.');
const hash = bytes => createHash('sha256').update(bytes).digest('hex').toUpperCase();
const wasmSha256 = hash(wasm), packageSha256 = hash(await readFile(archive));
const manifestPath = path.join(bundle, 'manifest.json');
const manifestBytes = await readFile(manifestPath);
const manifest = JSON.parse(manifestBytes.toString('utf8').replace(/^\uFEFF/, ''));
const fixtures = manifest.cases.flatMap(row => [row.guest, row.adapter, row.expected, row.dependency, row.frameworkLibrary,
    ...(row.packageFiles ?? [])].filter(Boolean));
if (manifest.gameplay) {
    const game = manifest.gameplay;
    fixtures.push(...game.scripts, game.original, game.privateDependency, ...Object.values(game.guests));
}
if (manifest.linkedGameplay) {
    const game = manifest.linkedGameplay;
    fixtures.push(...game.scripts, game.layoutAdapter, game.layoutGuest,
        ...Object.values(game.guests).flatMap(guest => game.windowsSdkManifestSha256
            ? [guest.assembly, guest.module, guest.rejectedManifest, guest.coins, guest.rejectedReloads]
            : [guest.assembly, guest.module]));
    if (game.wideLayoutAdapter) fixtures.push(game.wideLayoutAdapter);
    if (game.javascriptReplacement) fixtures.push(game.javascriptReplacement);
}
const probes = [
    ['hookCapabilities', '/LinkedGameplay/hook-capabilities.mjs'],
    ['guestCapabilities', '/LinkedGameplay/guest-capabilities.mjs']
].filter(([name]) => manifest[name]);
for (const [name] of probes) fixtures.push(...manifest[name].files);
const replayRoot = manifest.linkedGameplay ? '/LinkedGameplay' : '/replay';
const pageRoute = replayRoot + '/replay.html';
const bundleRoute = replayRoot + '/bundle/';
const fixturePaths = new Set(fixtures.map(value => bundleRoute + value.file));
const types = { '.html': 'text/html', '.wasm': 'application/wasm', '.mjs': 'text/javascript', '.js': 'text/javascript', '.json': 'application/json' };
const executable = [process.env.WIND_BROWSER_BINARY, 'C:/Program Files/Google/Chrome/Application/chrome.exe',
    'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe', '/usr/bin/google-chrome', '/usr/bin/chromium']
    .find(file => file && existsSync(file));
if (!executable) throw Error('Set WIND_BROWSER_BINARY to a Chromium executable.');

await mkdir(output, { recursive: true });
const fetched = new Set();
let complete;
const received = new Promise(resolve => { complete = resolve; });
const server = http.createServer(async (req, res) => {
    try {
        const route = decodeURIComponent(new URL(req.url, 'http://localhost').pathname);
        if (route === replayRoot + '/result' && req.method === 'POST') {
            let body = '';
            for await (const chunk of req) {
                body += chunk;
                if (body.length > 262144) throw Error('Replay result exceeds 256 KiB.');
            }
            const report = JSON.parse(body);
            res.writeHead(204).end();
            complete(report);
            return;
        }
        if (req.method !== 'GET') return res.writeHead(405).end();

        let file;
        if (route === '/replay/replay.html') file = path.join(import.meta.dirname, 'replay.html');
        else if (route === bundleRoute + 'manifest.json') file = manifestPath;
        else if (fixturePaths.has(route)) {
            file = path.resolve(bundle, route.slice(bundleRoute.length));
            if (!file.startsWith(bundle + path.sep)) return res.writeHead(404).end();
        } else {
            file = path.resolve(site, '.' + route);
            if (!file.startsWith(site + path.sep)) return res.writeHead(404).end();
        }
        if (!(await stat(file)).isFile()) return res.writeHead(404).end();
        res.writeHead(200, {
            'Content-Type': types[path.extname(file)] ?? 'application/octet-stream',
            'Cross-Origin-Opener-Policy': 'same-origin', 'Cross-Origin-Embedder-Policy': 'require-corp', 'Cache-Control': 'no-store'
        });
        res.on('finish', () => fetched.add(route));
        createReadStream(file).on('error', () => res.destroy()).pipe(res);
    } catch {
        res.writeHead(404).end();
    }
});

const profile = await mkdtemp(path.join(os.tmpdir(), 'wind-contract-replay-'));
await new Promise((resolve, reject) => { server.once('error', reject); server.listen(0, '127.0.0.1', resolve); });
const url = 'http://127.0.0.1:' + server.address().port + (manifest.linkedGameplay ? '/index.html?report' : pageRoute);
const browser = spawn(executable, ['--headless=new', '--no-first-run', '--no-default-browser-check', '--disable-background-networking',
    '--user-data-dir=' + profile, url], { stdio: ['ignore', 'ignore', 'pipe'], windowsHide: true });
let stderr = '';
browser.stderr.on('data', chunk => { stderr = (stderr + chunk).slice(-16000); });
browser.once('error', reason => complete({ error: reason.message }));
const exited = new Promise(resolve => browser.once('close', code => { complete({ error: 'Chromium exited with code ' + code }); resolve(); }));
const timer = setTimeout(() => complete({ error: 'Browser replay timed out.' }), 60_000);

try {
    const report = await received;
    const identityMatched = report.assemblyInformationalVersion?.split('+')[0] === version;
    const allFetched = [wasmPath, pageRoute, bundleRoute + 'manifest.json', ...fixturePaths].every(route => fetched.has(route));
    const completeReplay = !report.error && report.booted && identityMatched && allFetched && browser.pid > 0 && /HeadlessChrome\//.test(report.userAgent) &&
        report.cases?.length === manifest.cases.length && report.cases.every((row, i) => {
            const expected = manifest.cases[i];
            const contractEntry = expected.frameworkLibrary ? 'WebModProbe.runFrameworkIlContract' : 'WebModProbe.runLinkedContract';
            const packageMatched = expected.packageFiles ? row.entry === contractEntry &&
                row.packageFiles?.length === expected.packageFiles.length && row.packageFiles.every(({ packagePath, sha256 }, file) =>
                    packagePath === expected.packageFiles[file].packagePath && sha256 === expected.packageFiles[file].sha256) :
                mode === 'baseline' || expected.profile !== 'gc' || row.entry === 'WebModProbe.runFrameworkMapWithGarbageCollection';
            return row.suite === expected.suite && row.selector === expected.selector && row.guestSha256 === expected.guest.sha256 &&
                row.adapterSha256 === expected.adapter.sha256 && row.expectedSha256 === expected.expected.sha256 &&
                row.dependencySha256 === expected.dependency?.sha256 &&
                row.frameworkLibrarySha256 === expected.frameworkLibrary?.sha256 && packageMatched;
        });
    const passes = report.cases?.filter(row => row.matched).length ?? 0;
    if (report.linkedGameplay) {
        for (const replay of report.linkedGameplay.replays) {
            if (!replay.png && !replay.matched) continue;
            const bytes = Buffer.from(replay.png, 'base64');
            if (bytes.subarray(0, 8).toString('hex') !== '89504e470d0a1a0a') throw Error('Missing linked game canvas PNG');
            replay.canvasFile = 'frames-' + replay.initial + '-to-' + replay.replacement + (replay.recovery ? '-recovery' : '') + '.png';
            await writeFile(path.join(output, replay.canvasFile), bytes);
            delete replay.png;
        }
    }
    const linkedGameMatched = !manifest.linkedGameplay || (report.linkedGameplay?.matched &&
        ['/index.html', '/LinkedGameplay/linked-game.mjs', '/wind/wind-assets/engine.catalog'].every(route => fetched.has(route)) &&
        /^Wasm False /.test(report.playerInfo) &&
        fixtures.every(file => report.verifiedFiles?.[file.file] === file.sha256));
    const probesMatched = probes.every(([name, route]) => report[name]?.matched === true && fetched.has(route));
    const result = { target: 'browser-wasm', mode, site, wasmSha256, wasmBytes: wasm.length,
        package: { version, sha256: packageSha256, archive }, bundleManifestSha256: hash(manifestBytes),
        browserProcess: { executable, pid: browser.pid, url }, fetched: [...fetched].sort(),
        completeReplay, passes, expectedCases: manifest.cases.length, probesMatched,
        ...(manifest.linkedGameplay ? { linkedGameMatched } : {}), ...report };
    await writeFile(path.join(output, 'comparison.json'), JSON.stringify(result, null, 2) + '\n');
    if (!completeReplay || (mode === 'verify' &&
        (passes !== manifest.cases.length || (manifest.gameplay && !report.gameplay?.matched) || !linkedGameMatched || !probesMatched))) {
        const failedProbe = probes.find(([name]) => report[name]?.matched !== true)?.[0];
        throw Error(report.error ?? report[failedProbe]?.error ?? 'Browser replay differed. See ' + path.join(output, 'comparison.json'));
    }
    console.log(`${passes}/${manifest.cases.length} Chromium cases matched their desktop CLR observations.`);
    if (manifest.gameplay) console.log(`CoinGame with both award replacement orders matched: ${report.gameplay?.matched}.`);
    if (manifest.linkedGameplay) console.log('Linked coin game and native Wasm tuple layout matched in both replacement orders.');
} catch (reason) {
    await writeFile(path.join(output, 'browser.error.log'), reason.stack + '\n' + stderr);
    throw reason;
} finally {
    clearTimeout(timer);
    server.close();
    server.closeAllConnections();
    browser.kill();
    await exited;
    await rm(profile, { recursive: true, force: true, maxRetries: 6, retryDelay: 250 });
}
