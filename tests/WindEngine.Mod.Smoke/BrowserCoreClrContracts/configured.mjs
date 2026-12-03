import { createHash } from 'node:crypto';
import { copyFileSync, existsSync, mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import path from 'node:path';

const [command, site, reference, output, profile] = process.argv.slice(2);
const json = file => JSON.parse(readFileSync(file, 'utf8'));
const digest = data => createHash('sha256').update(data).digest('hex').toUpperCase();
const siteHash = digest(readFileSync(path.join(site, 'runtime', 'wasm', 'bootsharp.wasm')));
const entry = 'WebModProbe.runExternalCoreClrContract';

if (command === 'preflight') {
    const bindings = readFileSync(path.join(site, 'runtime/generated/modules/index.g.mjs'), 'utf8');
    for (const name of ['runExternalCoreClrContract', 'getExternalCoreClrPlayerVersion']) {
        if (!new RegExp('\\b' + name + '\\s*:').test(bindings))
            throw Error('Published site lacks ' + name + '. A test player with IncludeExternalCoreClrContracts is required.');
    }
    process.exit(0);
}
if (!['default', 'upstream-contracts'].includes(profile)) throw Error('Unknown test profile: ' + profile);
const trustedDefault = profile === 'default';
const groups = trustedDefault ? ['Smoke', 'GcContracts', 'ApiContracts', 'ApiVarargs'] : ['Smoke', 'GcContracts', 'ApiContracts'];
const groupFor = row => row.method === 'TestVarargsRejected' ? 'ApiVarargs' : row.suite;
const referenceSummary = json(path.join(reference, 'summary.json'));
if (referenceSummary.entry !== 'WebModProbe.runConformance' || referenceSummary.completed !== 98 ||
    referenceSummary.unexpected.length || referenceSummary.counts.passed !== 80 || referenceSummary.counts['browser-failed'] !== 18)
    throw Error('Expected a complete default 98-entry replay matching the fourth baseline.');
const planOnly = command === 'plan';
const pinFile = path.join(import.meta.dirname, '../NativeCoreClrContracts/pinned-adapters.tsv');
const [header, ...lines] = readFileSync(pinFile, 'utf8').trim().split(/\r?\n/);
if (header !== 'selector\tadapterSha256\tisolatedSetting') throw Error('Invalid pinned table.');
const pins = new Map(lines.map(line => { const [name, hash, setting] = line.split('\t'); return [name, {hash, setting}]; }));
const rows = readFileSync(path.join(reference, 'cases.jsonl'), 'utf8').trim().split(/\r?\n/).map(line => JSON.parse(line));
if (pins.size !== 98 || rows.length !== 98 || new Set(rows.map(row => row.name)).size !== 98) throw Error('Expected 98 distinct selectors.');
for (const row of rows) {
    const pin = pins.get(row.name);
    if (row.adapterSha256 !== pin?.hash || row.wasmSha256 !== referenceSummary.wasmSha256 ||
        row.status !== (pin.setting === '-' ? 'passed' : 'browser-failed'))
        throw Error('Default receipt and trusted player table disagree: ' + row.name);
}
const differences = rows.filter(row => pins.get(row.name).setting !== '-');
if (differences.length !== 18) throw Error('Expected 18 configured methods.');
const selected = trustedDefault ? rows : differences;
const plan = {entry, profile, targetWasmSha256: siteHash, legacyReferenceWasmSha256: referenceSummary.wasmSha256,
    pinnedTableSha256: digest(readFileSync(pinFile)), commonSha256: referenceSummary.commonSha256,
    selected: selected.length, maximumInstructions: 1_000_000, maximumDurationMs: 1_000};
if (command === 'prepare' || planOnly) {
    mkdirSync(output, {recursive: true});
    for (const group of groups) {
        const source = path.join(reference, group), destination = path.join(output, group);
        const sourceInputs = json(path.join(source, 'inputs.json')), original = json(path.join(source, 'adapters.json'));
        const payload = {};
        for (const row of selected.filter(row => groupFor(row) === group)) {
            const adapter = original[row.name];
            if (digest(Buffer.from(adapter, 'base64')) !== row.adapterSha256 || sourceInputs.hashes['CoreTests.dll'] !== row.sha256)
                throw Error('Original method/guest changed: ' + row.name);
            payload[row.name] = {selector: row.name, suite: row.suite, profile, setting: pins.get(row.name).setting, adapter,
                adapterSha256: row.adapterSha256, guestSha256: row.sha256};
        }
        const encoded = JSON.stringify(payload), hashes = {...sourceInputs.hashes, 'bootsharp.wasm': siteHash,
            'adapters.json': digest(encoded), 'pinned-adapters.tsv': plan.pinnedTableSha256};
        const inputs = {...sourceInputs, entry, profile, hashes, count: Object.keys(payload).length};
        mkdirSync(destination, {recursive: true});
        const existing = path.join(destination, 'inputs.json');
        if (existsSync(existing) && JSON.stringify(json(existing)) !== JSON.stringify(inputs))
            throw Error('A different replay occupies ' + destination);
        for (const name of ['CoreTests.dll', 'Common.dll']) {
            if (digest(readFileSync(path.join(source, name))) !== hashes[name]) throw Error('Changed input ' + name);
            copyFileSync(path.join(source, name), path.join(destination, name));
        }
        writeFileSync(existing, JSON.stringify(inputs, null, 2));
        writeFileSync(path.join(destination, 'adapters.json'), encoded);
    }
    writeFileSync(path.join(output, 'plan.json'), JSON.stringify(plan, null, 2) + '\n');
    console.log('Prepared ' + selected.length + ' selected adapters for ' + profile + '. Browser execution requires the opt-in published player.');
} else if (command === 'report') {
    const measured = [], unexpected = [];
    for (const group of groups) {
        const dir = path.join(output, group), batch = json(path.join(dir, 'adapters.json'));
        const replay = json(path.join(dir, 'replay.json')), hashes = replay.hashes;
        if (replay.profile !== profile || replay.entry !== entry || hashes['bootsharp.wasm'] !== siteHash ||
            hashes['pinned-adapters.tsv'] !== plan.pinnedTableSha256 || hashes['Common.dll'] !== plan.commonSha256)
            throw Error('Journal and current player or trusted table disagree: ' + group);
        for (const file of ['adapters.json', 'CoreTests.dll', 'Common.dll']) {
            if (digest(readFileSync(path.join(dir, file))) !== hashes[file]) throw Error('Changed replay input: ' + file);
        }
        const journal = readFileSync(path.join(dir, 'cases.jsonl'), 'utf8').trim().split(/\r?\n/).map(line => JSON.parse(line));
        const observed = new Set();
        for (const row of journal) {
            const item = batch[row.name], pin = pins.get(row.name);
            const original = selected.find(method => method.name === row.name && groupFor(method) === group);
            if (!item || !pin || !original || original.sha256 !== item.guestSha256 || item.guestSha256 !== hashes['CoreTests.dll'] ||
                item.profile !== profile || pin.setting !== item.setting || pin.hash !== item.adapterSha256 ||
                digest(Buffer.from(item.adapter, 'base64')) !== pin.hash || observed.has(row.name))
                throw Error('Unexpected configured result: ' + row.name);
            if (row.status !== 'browser-aborted' && !row.playerVersion) throw Error('Missing runtime version: ' + row.name);
            observed.add(row.name);
            const expected = trustedDefault && pin.setting !== '-' ? 'expected-default' : 'passed';
            if (row.status !== expected || (expected === 'expected-default' && !row.diagnostic)) unexpected.push(row.name);
            measured.push({name: row.name, suite: item.suite, profile, setting: trustedDefault ? null : item.setting, sha256: item.guestSha256,
                adapterSha256: item.adapterSha256, wasmSha256: siteHash, playerVersion: row.playerVersion ?? null,
                status: row.status, ms: row.ms ?? null, diagnostic: row.diagnostic ?? null});
        }
        if (observed.size !== Object.keys(batch).length) throw Error('Incomplete group: ' + group);
    }
    if (measured.length !== selected.length) throw Error('Incomplete test profile journal.');
    const versions = [...new Set(measured.map(row => row.playerVersion).filter(Boolean))];
    if (versions.length > 1) throw Error('The player version changed between batches.');
    const counts = {};
    for (const row of measured) counts[row.status] = (counts[row.status] ?? 0) + 1;
    const summary = {...plan, playerVersion: versions[0] ?? null, completed: measured.length, counts, unexpected};
    writeFileSync(path.join(output, 'cases.jsonl'), measured.map(row => JSON.stringify(row)).join('\n') + '\n');
    writeFileSync(path.join(output, 'summary.json'), JSON.stringify(summary, null, 2) + '\n');
    console.log(JSON.stringify(summary, null, 2));
    if (unexpected.length) process.exitCode = 1;
} else throw Error('Expected preflight, plan, prepare or report.');
