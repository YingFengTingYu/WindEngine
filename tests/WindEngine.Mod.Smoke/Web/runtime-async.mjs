export async function runRuntimeAsyncChecks(player, fs, load, captureFrame, drawFrames, report) {
    const root = 'runtime-async';
    const manifest = JSON.parse(await load(root + '/manifest.json'));
    const verifiedFiles = {};

    async function loadVerified(file) {
        const bytes = await load(root + '/' + file, true);
        const sha256 = await hash(bytes);
        if (sha256 !== manifest.files[file]) throw Error(file + ': differs from the desktop replay input.');
        verifiedFiles[file] = sha256;
        return bytes;
    }

    const frameModes = [];
    for (const mode of ['off', 'on']) {
        const entry = 'frames/' + mode + '/FrameGuest';
        const [guest, symbols] = await Promise.all([loadVerified(entry + '.dll'), loadVerified(entry + '.pdb')]);
        const frames = [];
        player.presentCoinGameFrame = captureFrame(frames);
        report('FrameGuest runtime-async=' + mode + '\n');
        report(player.runRuntimeAsyncFrameGame(guest, symbols));
        const canvas = document.getElementById('runtime-async-' + mode);
        const png = drawFrames(canvas, frames, 22, 408);
        const observations = await Promise.all(frames.map(async ({ stage, image }) => ({
            stage,
            score: Array.from({ length: image.width }, (_, index) => image.data[index * 4]).filter(red => red === 255).length,
            entityMarker: image.data[image.width * 4] === 255,
            rgbaSha256: await hash(image.data)
        })));
        frameModes.push({ mode, guestSha256: verifiedFiles[entry + '.dll'], pdbSha256: verifiedFiles[entry + '.pdb'], observations, png });
        report('Browser canvas RGBA readback = ' + frames.length + ' frames (runtime-async=' + mode + ')\n');
    }
    if (JSON.stringify(frameModes[0].observations) !== JSON.stringify(frameModes[1].observations)) {
        throw Error('The runtime-async compiler modes produced different game frames.');
    }
    report('All 22 browser framebuffers matched across compiler modes.\n');

    const replay = '/runtime-async-replay';
    await Promise.all(Object.keys(manifest.files).filter(file => !file.startsWith('frames/')).map(async file => {
        const bytes = await loadVerified(file);
        const destination = replay + '/' + file;
        fs.mkdirTree(destination.slice(0, destination.lastIndexOf('/')));
        fs.writeFile(destination, bytes);
    }));
    const runtimeContracts = player.runRuntimeAsyncContracts(replay + '/contracts');
    report(runtimeContracts);
    const frameworkReplay = player.runClrReplay(replay + '/frameworks');
    report(frameworkReplay);
    const frameworkManifest = JSON.parse(new TextDecoder().decode(fs.readFile(replay + '/frameworks/clr.json')));
    const frameworkGuests = frameworkManifest.map(fixture => ({
        fixture: fixture.Name,
        targetFramework: fixture.TargetFramework,
        systemRuntimeReference: fixture.SystemRuntimeReference,
        oracle: fixture.CoreClr,
        sha256: verifiedFiles['frameworks/' + fixture.Name + '/' + fixture.Entry],
        expected: fixture.Results
    }));
    const { bclPrimary, bclReplay, bclError } = compareGlobalization(player, fs, replay, report);
    const browserBrands = (await navigator.userAgentData?.getHighEntropyValues(['fullVersionList']))?.fullVersionList;
    return { package: manifest.package, browserBrands, userAgent: navigator.userAgent,
        frameModes, runtimeContracts, frameworkReplay, frameworkGuests, bclPrimary, bclReplay, bclError, verifiedFiles };
}

function compareGlobalization(player, fs, replay, report) {
    const directory = replay + '/bcl';
    const filename = directory + '/clr.json';
    const original = fs.readFile(filename);
    const invariant = fs.readFile(replay + '/bcl-invariant/clr.json');
    const decoder = new TextDecoder();
    const primaryFixtures = JSON.parse(decoder.decode(original));
    const invariantFixtures = JSON.parse(decoder.decode(invariant));
    const primaryMatches = [];
    const differences = [];
    let bclReplay = '';
    let bclError;

    function findMismatches(fixture, cases) {
        fs.writeFile(filename, JSON.stringify([{ ...fixture, Results: Object.fromEntries(cases) }]));
        try {
            player.runClrReplay(directory);
            return [];
        } catch {
            if (cases.length === 1) return [cases[0][0]];
            const middle = Math.ceil(cases.length / 2);
            return [...findMismatches(fixture, cases.slice(0, middle)), ...findMismatches(fixture, cases.slice(middle))];
        }
    }

    try {
        let matchesPrimary = true;
        try {
            player.runClrReplay(directory);
        } catch {
            matchesPrimary = false;
        }
        for (const fixture of primaryFixtures) {
            const cases = Object.entries(fixture.Results);
            const control = invariantFixtures.find(item => item.Name === fixture.Name).Results;
            const mismatches = matchesPrimary ? [] : findMismatches(fixture, cases);
            const differentInInvariant = cases.filter(([name, expected]) => control[name] !== expected).map(([name]) => name);
            primaryMatches.push({ fixture: fixture.Name, matched: cases.length - mismatches.length,
                count: cases.length, mismatches, differentInInvariant });
            report('Windows default CLR 11 ' + fixture.Name + ': ' + (cases.length - mismatches.length) + '/' + cases.length +
                ' matched' + (mismatches.length ? ' (differing cases ' + mismatches.join(', ') + ')' : '') + '.\n');
            for (const [mode, expected] of cases) {
                if (mismatches.includes(mode) && typeof expected === 'string' && expected.length === 2048 &&
                    control[mode]?.length === expected.length) {
                    for (let index = 0; index < expected.length; index += 8) {
                        const windows = expected.slice(index, index + 8);
                        const invariant = control[mode].slice(index, index + 8);
                        if (windows !== invariant) {
                            const codeUnit = (Number(mode) * 256 + index / 8).toString(16).toUpperCase().padStart(4, '0');
                            differences.push({ mode: Number(mode), codeUnit,
                                windows: { upper: windows.slice(0, 4), lower: windows.slice(4) },
                                invariant: { upper: invariant.slice(0, 4), lower: invariant.slice(4) } });
                        }
                    }
                }
            }
        }
        fs.writeFile(filename, invariant);
        bclReplay = player.runClrReplay(directory);
        report('Invariant globalization CLR 11 control\n' + bclReplay);
        if (primaryMatches.some(({ mismatches, differentInInvariant }) =>
            mismatches.join(',') !== differentInInvariant.join(','))) {
            throw Error('The Windows-default mismatches differ from the invariant CLR control.');
        }
    } catch (error) {
        bclError = String(error);
        report('Ordinal replay failed: ' + bclError + '\n');
    } finally {
        fs.writeFile(filename, original);
    }
    return { bclPrimary: { globalization: 'Windows default', fixtures: primaryMatches, differences },
        bclReplay, bclError };
}

async function hash(bytes) {
    const digest = new Uint8Array(await crypto.subtle.digest('SHA-256', bytes));
    return Array.from(digest, b => b.toString(16).padStart(2, '0')).join('').toUpperCase();
}
