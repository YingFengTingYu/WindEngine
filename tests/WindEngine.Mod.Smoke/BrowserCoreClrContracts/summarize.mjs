import { createHash } from 'node:crypto';
import { readFileSync, writeFileSync } from 'node:fs';
import path from 'node:path';

const [output, check] = process.argv.slice(2);
const json = filename => JSON.parse(readFileSync(filename, 'utf8'));
const hash = data => createHash('sha256').update(data).digest('hex').toUpperCase();
const groups = ['Smoke', 'GcContracts', 'ApiContracts', 'ApiVarargs'];
const baseline = json(path.join(import.meta.dirname, 'fourth-default.json'));
const known = new Map(Object.entries(baseline.differences).flatMap(([reason, names]) => names.map(name => [name, reason])));
const entries = readFileSync(path.join(output, 'entries.tsv'), 'utf8').trim().split(/\r?\n/).slice(1)
    .map(line => line.split('\t'));
const receipts = new Map(), unexpected = [];
let wasmSha256, commonSha256;
for (const group of groups) {
    const file = name => path.join(output, group, name);
    const inputs = json(file('inputs.json')), adapters = json(file('adapters.json'));
    const methods = new Map(json(file('methods.json')).map(row => [row.name, row]));
    const journal = readFileSync(file('cases.jsonl'), 'utf8').trim().split(/\r?\n/).map(line => JSON.parse(line));
    for (const name of ['CoreTests.dll', 'Common.dll', 'adapters.json'])
        if (hash(readFileSync(file(name))) !== inputs.hashes[name]) throw Error('Changed replay input: ' + group + '/' + name);
    wasmSha256 ??= inputs.hashes['bootsharp.wasm'];
    commonSha256 ??= inputs.hashes['Common.dll'];
    if (wasmSha256 !== inputs.hashes['bootsharp.wasm'] || commonSha256 !== inputs.hashes['Common.dll'] ||
        journal.length !== inputs.count || journal.length !== methods.size) throw Error('Inconsistent group: ' + group);
    for (const {name, status, diagnostic, ms} of journal) {
        const method = methods.get(name);
        if (!method || receipts.has(name) || method.sha256 !== inputs.hashes['CoreTests.dll'] ||
            method.adapterSha256 !== hash(Buffer.from(adapters[name], 'base64')))
            throw Error('Unknown, duplicated or changed method: ' + name);
        const expected = known.has(name) ? 'browser-failed' : 'passed';
        if (status !== expected) unexpected.push({name, expected, actual: status});
        receipts.set(name, {...method, status, ms, diagnostic: diagnostic ?? null, wasmSha256,
            referenceProfileDifference: known.get(name) ?? null});
    }
}
const rows = entries.map(([suite, name, sha]) => {
    const row = receipts.get(name);
    if (!row || suite !== row.suite || sha !== row.sha256) throw Error('Missing or mismatched original method: ' + name);
    return row;
});
if (rows.length !== 98 || receipts.size !== 98 || [...known.keys()].some(name => !receipts.has(name)))
    throw Error('Incomplete upstream selection or stale baseline.');
const serializedRows = rows.map(row => JSON.stringify(row)).join('\n') + '\n';
const counts = {}, suites = {};
for (const row of rows) {
    counts[row.status] = (counts[row.status] ?? 0) + 1;
    const perSuite = suites[row.suite] ??= {};
    perSuite[row.status] = (perSuite[row.status] ?? 0) + 1;
}
const summary = {revision: '9a8ce810b75da72cc0c0e55c2c21480f9287c64c', entry: 'WebModProbe.runConformance',
    wasmSha256, commonSha256, workers: 1, profile: 'default', maximumInstructions: 1_000_000,
    maximumDurationMs: 1_000, selected: 98, completed: rows.length, unrun: 98 - rows.length, counts, suites, unexpected};
const serializedSummary = JSON.stringify(summary, null, 2) + '\n';
if (check === '--validate') {
    if (readFileSync(path.join(output, 'cases.jsonl'), 'utf8') !== serializedRows ||
        readFileSync(path.join(output, 'summary.json'), 'utf8') !== serializedSummary)
        throw Error('Archived aggregate and raw group results disagree.');
} else {
    writeFileSync(path.join(output, 'cases.jsonl'), serializedRows);
    writeFileSync(path.join(output, 'summary.json'), serializedSummary);
}
console.log(JSON.stringify(summary, null, 2));
if (['--check', '--validate'].includes(check) && unexpected.length) process.exitCode = 1;
