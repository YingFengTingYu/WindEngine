import fs from 'node:fs';
import path from 'node:path';

const root = path.resolve(import.meta.dirname, '..');
const check = process.argv.includes('--check');
const crlf = new Set([
    '.cs',
    '.csproj',
    '.props',
    '.targets',
    '.config',
    '.xml',
    '.plist',
    '.appxmanifest',
    '.md',
    '.ps1',
    '.slnx',
]);
const textExtensions = new Set([
    ...crlf,
    '.json',
    '.json5',
    '.js',
    '.mjs',
    '.cjs',
    '.sh',
    '.c',
    '.h',
    '.hpp',
    '.cpp',
    '.m',
    '.mm',
    '.py',
    '.ets',
    '.ts',
    '.java',
    '.html',
    '.css',
    '.svg',
    '.txt',
    '.hlsl',
    '.glsl',
    '.vert',
    '.frag',
    '.metal',
    '.wgsl',
    '.slang',
    '.cpu',
    '.cmake',
    '.editorconfig',
    '.gitignore',
    '.gitattributes',
]);
const textNames = new Set([
    'CMakeLists.txt',
    'Dockerfile',
    '.editorconfig',
    '.gitignore',
    '.gitattributes',
    '.clang-format',
    '.prettierignore',
]);
const decoder = new TextDecoder('utf-8', { fatal: true });
let changes = 0,
    inspected = 0;
function walk(directory) {
    for (const entry of fs.readdirSync(directory, { withFileTypes: true })) {
        const file = path.join(directory, entry.name);
        const relative = path.relative(root, file).replaceAll('\\', '/');
        if (entry.isDirectory()) {
            if (
                !['bin', 'obj', '.git', 'artifacts', 'node_modules'].includes(entry.name) &&
                relative !== 'licenses/components'
            )
                walk(file);
        } else if (textExtensions.has(path.extname(file).toLowerCase()) || textNames.has(entry.name)) {
            inspected++;
            const bytes = fs.readFileSync(file);
            const original = decoder.decode(bytes);
            let text = original.replace(/^\uFEFF/, '').replace(/\r\n?/g, '\n');
            if (path.extname(file).toLowerCase() === '.json') text = JSON.stringify(JSON.parse(text), null, 4);
            text = text.replace(/[\t ]+$/gm, '').replace(/\n*$/, '\n');
            if (crlf.has(path.extname(file).toLowerCase())) text = text.replaceAll('\n', '\r\n');
            const formatted = Buffer.from(text, 'utf8');
            if (!bytes.equals(formatted)) {
                changes++;
                if (check) {
                    if (changes <= 25) console.log(relative);
                } else fs.writeFileSync(file, formatted);
            }
        }
    }
}
walk(root);
console.log(`${inspected} text files checked; ${changes} ${check ? 'need formatting' : 'formatted'}.`);
if (check && changes) process.exitCode = 1;
