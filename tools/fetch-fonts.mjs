import fs from 'node:fs';
import path from 'node:path';
import crypto from 'node:crypto';
const root = path.resolve(import.meta.dirname, '..');
const records = JSON.parse(fs.readFileSync(path.join(root, 'provenance/fonts.json'), 'utf8'));
const hash = (data) => crypto.createHash('sha256').update(data).digest('hex');
await Promise.all(
    records.map(async (record) => {
        const target = path.resolve(root, record.file);
        if (!target.startsWith(root + path.sep)) throw new Error(`Invalid font path: ${record.file}`);
        if (fs.existsSync(target) && hash(fs.readFileSync(target)) === record.sha256) {
            console.log(`Verified ${record.file}`);
            return;
        }
        // Derived tables are tracked in Git. Only byte-identical upstream files can be restored here.
        if (!record.url || process.argv.includes('--verify')) throw new Error(`Missing or changed font: ${record.file}`);
        const response = await fetch(record.url);
        if (!response.ok) throw new Error(`${response.status}: ${record.url}`);
        const data = Buffer.from(await response.arrayBuffer());
        if (data.length !== record.bytes || hash(data) !== record.sha256)
            throw new Error(`Font download does not match the locked SHA-256: ${record.file}`);
        fs.mkdirSync(path.dirname(target), { recursive: true });
        fs.writeFileSync(target, data);
        console.log(`Restored ${record.file}: ${data.length} bytes`);
    }),
);
