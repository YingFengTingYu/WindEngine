#!/usr/bin/env node
// Stage a published game into a game-owned DevEco project. No engine source reference is needed.
import fs from 'node:fs';
import path from 'node:path';
import { spawnSync } from 'node:child_process';
import { parseArgs } from 'node:util';
const { values } = parseArgs({
    options: {
        project: { type: 'string' },
        publish: { type: 'string' },
        abi: { type: 'string', default: 'arm64-v8a' },
        library: { type: 'string', multiple: true, default: [] },
        hvigor: { type: 'string' },
        'without-core-speech': { type: 'boolean', default: false },
        mode: { type: 'string', default: 'release' },
    },
});
if (
    !values.project ||
    !values.publish ||
    !['arm64-v8a', 'x86_64'].includes(values.abi) ||
    !['debug', 'release'].includes(values.mode)
)
    throw new Error(
        'Usage: node stage-hap.mjs --project <DevEco project> --publish <dotnet publish> [--abi arm64-v8a|x86_64] [--library extra.so] [--hvigor hvigorw.js] [--without-core-speech]',
    );
const project = path.resolve(values.project);
const publish = path.resolve(values.publish);
if (!fs.existsSync(path.join(project, 'entry/src/main/module.json5')))
    throw new Error('Missing game-owned entry module.');
if (!fs.existsSync(path.join(publish, 'libgame.so')))
    throw new Error('Publish the game with AssemblyName=game before staging.');
const native = path.resolve(import.meta.dirname);
const arkts = path.resolve(native, '../arkts');
const cpp = path.join(project, 'entry/src/main/cpp');
const libraries = path.join(project, 'entry/libs', values.abi);
fs.mkdirSync(cpp, { recursive: true });
fs.mkdirSync(libraries, { recursive: true });
for (const name of ['CMakeLists.txt', 'napi_init.cpp'])
    fs.copyFileSync(path.join(native, name), path.join(cpp, name));
fs.cpSync(path.join(publish, 'wind-assets'), path.join(project, 'entry/src/main/resources/resfile/wind-assets'), { recursive: true });
const appIcons = path.join(publish, 'wind/app-icon');
if (fs.existsSync(appIcons)) {
    for (const directory of ['AppScope/resources/base/media', 'entry/src/main/resources/base/media'])
        fs.cpSync(appIcons, path.join(project, directory), { recursive: true });
}
const windEts = path.join(project, 'entry/src/main/ets/wind');
fs.cpSync(arkts, windEts, {
    recursive: true,
    filter: file => !values['without-core-speech'] || path.basename(file) !== 'HarmonySpeech.ets',
});
for (const file of [
    ...fs
        .readdirSync(publish)
        .filter((name) => name.endsWith('.so'))
        .map((name) => path.join(publish, name)),
    ...values.library,
])
    fs.copyFileSync(file, path.join(libraries, path.basename(file)));
const profileFile = path.join(project, 'entry/build-profile.json5');
// A developer may use JSON5 syntax and custom build options; only the supplied strict-JSON sample is adjusted automatically.
try {
    const profile = JSON.parse(fs.readFileSync(profileFile, 'utf8'));
    profile.buildOption.externalNativeOptions.abiFilters = [values.abi];
    fs.writeFileSync(profileFile, JSON.stringify(profile, null, 2) + '\n');
} catch {
    console.log('Keep the game build-profile ABI settings; verify they match ' + values.abi);
}
if (values.hvigor) {
    const result = spawnSync(
        process.execPath,
        [
            path.resolve(values.hvigor),
            '--mode',
            'module',
            '-p',
            'product=default',
            '-p',
            'module=entry@default',
            '-p',
            `buildMode=${values.mode}`,
            'assembleHap',
            '--no-daemon',
        ],
        { cwd: project, stdio: 'inherit' },
    );
    if (result.error) throw result.error;
    if (result.status !== 0) process.exit(result.status ?? 1);
}
console.log('Staged: ' + project);
