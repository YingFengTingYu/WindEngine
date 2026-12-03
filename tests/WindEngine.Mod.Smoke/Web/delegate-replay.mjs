const FRAMEWORK_CASE = /^[A-Za-z]+$/;
const FRAME_RESULT = /award= *\d+ total= *\d+ bar= *\d+px$/;
const GAME_PASSED = 'PASS WindEngine player Mod game loop';

export async function runDelegateChecks(player, load, gameScripts, mathNet, baseline, captureFrame, drawFrames, report) {
    const root = 'delegates/';
    const manifest = JSON.parse(await load(root + 'manifest.json'));
    const assemblyInformationalVersion = player.getDelegatePlayerVersion();
    if (assemblyInformationalVersion !== manifest.package.assemblyInformationalVersion) {
        throw Error('The browser player uses a different Mod package: ' + assemblyInformationalVersion);
    }
    const privateDependencySha256 = await hash(mathNet);
    if (privateDependencySha256 !== manifest.privateDependencySha256) {
        throw Error('MathNet.Numerics.dll differs from the x64 replay input.');
    }

    const verifiedFiles = {};
    const images = {};
    for (const [file, expected] of Object.entries(manifest.files)) {
        const bytes = await load(root + file, true);
        const sha256 = await hash(bytes);
        if (sha256 !== expected) throw Error(file + ': differs from the x64 replay input.');
        verifiedFiles[file] = sha256;
        images[file] = bytes;
    }

    const expected = new TextDecoder().decode(images['expected.txt']);
    const frameworkLog = player.runFrameworkMap(images['Adapter.dll'], images['FrameworkMap.dll'], expected);
    report('Framework interface maps\n' + frameworkLog);
    const frameworkMap = compareFrameworkMaps(expected, frameworkLog, manifest);

    const baselineObservations = await frameObservations(baseline.frames);
    const baselineLines = lines(baseline.log);
    const original = {
        frames: baselineObservations,
        frameLines: baselineLines.filter(line => FRAME_RESULT.test(line)),
        matched: equal(baselineLines, [...manifest.frames, GAME_PASSED])
    };
    const replays = [];
    for (const { initial, replacement, awardCalls: expectedAwards } of manifest.replays) {
        const frames = [];
        player.presentCoinGameFrame = captureFrame(frames);
        const initialFile = initial + '/CSharpAwards.dll';
        const replacementFile = replacement + '/CSharpAwards.dll';
        const output = player.runDelegateCoinGame(...gameScripts, images[initialFile], images[replacementFile], mathNet);
        const order = initial + '-to-' + replacement;
        report('CoinGame ' + order + '\n' + output);
        const png = drawFrames(document.getElementById('delegate-frames-' + initial), frames, 11);
        const observations = await frameObservations(frames);
        const run = lines(output);
        const expectedFrames = manifest.frames.flatMap(line => {
            if (line.startsWith('+ C# DLL ')) return [expectedAwards[0], line];
            if (line.startsWith('Reload Lua ')) return [expectedAwards[1], line];
            if (line.startsWith('Unload JavaScript ')) return [expectedAwards[2], line];
            return [line];
        });
        replays.push({ order, initial, replacement, initialGuestSha256: verifiedFiles[initialFile],
            replacementGuestSha256: verifiedFiles[replacementFile], frames: observations,
            frameLines: run.filter(line => FRAME_RESULT.test(line)),
            awardCalls: run.filter(line => line.startsWith('Delegate awards (')),
            matched: equal(run, [...expectedFrames, GAME_PASSED]) && equal(observations, baselineObservations), png });
    }
    const browserBrands = (await navigator.userAgentData?.getHighEntropyValues(['fullVersionList']))?.fullVersionList;
    return { package: manifest.package, assemblyInformationalVersion, nativeX64PlayerSha256: manifest.nativeX64PlayerSha256,
        userAgent: navigator.userAgent, browserBrands, verifiedFiles, privateDependencySha256, original, replays, frameworkMap,
        passed: frameworkMap.matched && original.matched && replays.every(replay => replay.matched) };
}

function compareFrameworkMaps(expected, actual, manifest) {
    const referenceLines = lines(expected);
    const observedLines = lines(actual);
    const summary = 'PASS framework interface maps matched ' + referenceLines.length + ' lines from the desktop CLR.';
    const readCases = input => {
        const cases = {};
        let name;
        for (const line of input) {
            if (FRAMEWORK_CASE.test(line)) {
                name = line;
                cases[name] = [];
            } else if (name) {
                cases[name].push(line);
            }
        }
        return cases;
    };
    const reference = readCases(referenceLines);
    const summaryIndex = observedLines.indexOf(summary);
    const observed = readCases(summaryIndex < 0 ? observedLines : observedLines.slice(0, summaryIndex));
    const cases = Object.entries(reference).map(([name, expected]) => ({
        name, expected, actual: observed[name] ?? [], matched: equal(expected, observed[name])
    }));
    const observationCount = cases.reduce((count, item) => count + item.expected.length, 0);
    const matched = cases.length === manifest.frameworkCaseCount && observationCount === manifest.frameworkObservationCount &&
        equal([...referenceLines, summary], observedLines);
    return { caseCount: cases.length, observationCount, matched, cases };
}

function lines(text) {
    return text.replace(/\r?\n$/, '').split(/\r?\n/);
}

function equal(left, right) {
    return JSON.stringify(left) === JSON.stringify(right);
}

async function frameObservations(frames) {
    return await Promise.all(frames.map(async ({ stage, image }) => ({
        stage, width: image.width, height: image.height, rgbaSha256: await hash(image.data)
    })));
}

async function hash(bytes) {
    const digest = new Uint8Array(await crypto.subtle.digest('SHA-256', bytes));
    return Array.from(digest, value => value.toString(16).padStart(2, '0')).join('').toUpperCase();
}
