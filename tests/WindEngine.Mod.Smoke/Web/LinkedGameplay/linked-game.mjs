export async function playLinkedGame(player, fixture, loadPinned, fingerprint) {
    const decoder = new TextDecoder();
    const scripts = (await Promise.all(fixture.scripts.map(loadPinned))).map(bytes => decoder.decode(bytes));
    const replacementJs = fixture.javascriptReplacement ? decoder.decode(await loadPinned(fixture.javascriptReplacement)) : '';
    const guests = Object.fromEntries(await Promise.all(Object.entries(fixture.guests).map(async ([name, entry]) => [
        name, { assembly: await loadPinned(entry.assembly), module: await loadPinned(entry.module), bonus: entry.bonus }
    ])));
    const [layoutAdapter, layoutGuest] = await Promise.all([loadPinned(fixture.layoutAdapter), loadPinned(fixture.layoutGuest)]);
    const values = output => output.trim().split(/\r?\n/).map(Number);
    const native = values(player.getNativeTupleLayout());
    const interpreted = values(player.getInterpretedTupleLayout(layoutAdapter, layoutGuest));
    const fixedMarkers = [4, 12, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 7, 17, 18, 19, 20, 21, 22, 23];
    const awardStride = native[fixedMarkers.length];
    const awardBytes = start => Array.from({ length: awardStride }, (_, i) => i < 10 ? start + i : 0);
    const markers = [...fixedMarkers, awardStride, 2 * awardStride, ...awardBytes(33), ...awardBytes(49)];
    const same = (left, right) => JSON.stringify(left) === JSON.stringify(right);
    const layout = { native, interpreted, markers, awardStride,
        matched: [12, 16].includes(awardStride) && same(native, markers) && same(interpreted, native) };
    if (fixture.wideLayoutAdapter) {
        const adapter = await loadPinned(fixture.wideLayoutAdapter);
        const nativeWide = values(player.getNativeWideTupleLayout());
        const interpretedWide = values(player.getInterpretedTupleLayout(adapter, layoutGuest));
        const [size, stride, scale, balance, tail] = nativeWide;
        const validRow = size === stride && scale === 0 && balance >= 2 && tail >= balance + 16 && tail < size;
        layout.wide = { native: nativeWide, interpreted: interpretedWide,
            matched: nativeWide.length === 14 && validRow && same(nativeWide.slice(5, 9), [33, 126, 1, 128]) &&
                same(nativeWide, interpretedWide) };
        layout.matched &&= layout.wide.matched;
    }

    const replays = [];
    const orders = [{ initial: 'net10.0', replacement: 'net11.0' }, { initial: 'net11.0', replacement: 'net10.0' }];
    if (fixture.windowsSdkManifestSha256) orders.push(...orders.map(order => ({ ...order, recovery: true })));
    for (const { initial, replacement, recovery = false } of orders) {
        const first = guests[initial], second = guests[replacement];
        const swapJs = recovery && fixture.javascriptReplacement;
        const wideFrames = [
            ['+ C# DLL', 28 + first.bonus],
            ...(recovery ? [['Missing module', 28 + first.bonus], ['Stale module', 28 + first.bonus], ['Failed entry', 28]] : []),
            ['Reload C# DLL', 28 + second.bonus],
            ...(swapJs ? [['Reload JavaScript', 42 + second.bonus]] : []),
            ['Reload Lua', (swapJs ? 45 : 30) + second.bonus], ['Unload JavaScript', swapJs ? 15 : 15 + second.bonus]
        ];
        const expectedFrames = [
            ['Idle', 0], ['Base game', 11], ['+ Lua', 14], ['+ JavaScript', 28],
            ...wideFrames, ['Unload C# DLL', 15], ['Unload Lua', 11], ['Deny ungranted API', 11], ['Resume base game', 11]
        ];
        const frames = [];
        player.presentCoinGameFrame = (stage, pixels, width, height) => {
            if (width < 60 || height < 10 || pixels.length !== width * height) throw Error(stage + ': invalid framebuffer');
            const data = new ImageData(width, height);
            for (let i = 0, byte = 0; i < pixels.length; i++, byte += 4) {
                const argb = pixels[i];
                data.data[byte] = (argb >>> 16) & 255;
                data.data[byte + 1] = (argb >>> 8) & 255;
                data.data[byte + 2] = argb & 255;
                data.data[byte + 3] = argb >>> 24;
            }
            frames.push({ stage, data });
        };
        let log;
        try {
            const args = [...scripts, first.assembly, first.module, second.assembly, second.module, first.bonus, second.bonus];
            let output;
            if (recovery) {
                const rejected = await loadPinned(fixture.guests[replacement].rejectedManifest);
                output = swapJs ? player.runLinkedCoinScriptRecovery(...args, rejected, replacementJs)
                    : player.runLinkedCoinRecovery(...args, rejected);
            } else {
                output = player.runLinkedCoinGame(...args);
            }
            log = output.trimEnd().split(/\r?\n/);
            if (fixture.windowsSdkManifestSha256) {
                const reference = fixture.guests[initial][recovery ? 'rejectedReloads' : 'coins'];
                const expected = decoder.decode(await loadPinned(reference)).trimEnd().split(/\r?\n/);
                if (!same(log, expected)) throw Error('Game transcript differs from the Windows player.\n' + output);
            }
        } catch (reason) {
            replays.push({ initial, replacement, recovery, matched: false, error: reason.stack || String(reason) });
            continue;
        }
        const scoreLines = log.map(line => line.match(/^(.+?)\s+award=\s*(\d+) total=\s*(\d+) bar=\s*(\d+)px$/))
            .filter(Boolean).map(([, stage, award, total, bar]) => ({ stage, award: Number(award), total: Number(total), bar: Number(bar) }));
        let runningScore = 0;
        const expectedScores = expectedFrames.map(([stage, award]) => {
            if (stage !== 'Deny ungranted API') runningScore += award;
            return { stage, award, total: runningScore, bar: award };
        });
        const wideScores = log.map(line => line.match(/^Wide score (.+) total=(\d+) save=([0-9A-F]+)$/))
            .filter(Boolean).map(([, stage, total, save]) => ({ stage, total, save }));
        let runningWideScore = 0n;
        const expectedWideScores = wideFrames.map(([stage, award]) => {
            runningWideScore = runningWideScore * 2n + ((1n << 136n) + 1n) * BigInt(award);
            const hex = runningWideScore.toString(16).toUpperCase();
            return { stage, total: runningWideScore.toString(), save: hex.padStart(hex.length + hex.length % 2, '0') };
        });
        if (!same(scoreLines, expectedScores) || !same(wideScores, expectedWideScores) ||
            log.at(-1) !== 'PASS WindEngine player Mod game loop' ||
            !same(frames.map(frame => frame.stage), expectedFrames.map(([stage]) => stage))) {
            throw Error(initial + ' to ' + replacement + ': inconsistent score/frame stages\n' + log.join('\n'));
        }

        const canvas = document.createElement('canvas');
        canvas.width = frames[0].data.width + 180;
        const rowHeight = frames[0].data.height + 6;
        canvas.height = frames.length * rowHeight;
        document.body.append(canvas);
        const ctx = canvas.getContext('2d', { willReadFrequently: true });
        ctx.fillStyle = '#101820';
        ctx.fillRect(0, 0, canvas.width, canvas.height);
        ctx.fillStyle = '#e3e8ed';
        ctx.font = '12px monospace';
        const observations = [];
        for (const [i, { stage, data }] of frames.entries()) {
            const y = i * rowHeight;
            ctx.fillText(stage, 5, y + 18);
            ctx.putImageData(data, 180, y);
            const rgba = ctx.getImageData(180, y, data.width, data.height).data;
            if (!rgba.every((channel, idx) => channel === data.data[idx])) throw Error(stage + ': canvas readback differs');
            const barStart = ((6 * data.width) + 4) * 4;
            const barEnd = barStart + 56 * 4;
            const bar = rgba.slice(barStart, barEnd);
            const green = [81, 213, 156, 255], background = [25, 38, 60, 255];
            if (!bar.every((channel, idx) => channel === (idx < expectedFrames[i][1] * 4 ? green : background)[idx % 4])) {
                throw Error(stage + ': browser pixels differ from the expected award bar');
            }
            observations.push({ ...scoreLines[i], width: data.width, height: data.height, pixelsSha256: await fingerprint(rgba) });
        }
        replays.push({ initial, replacement, recovery, log, observations, wideScores, matched: true,
            png: canvas.toDataURL('image/png').slice('data:image/png;base64,'.length) });
    }
    return { layout, replays, matched: layout.matched && replays.every(replay => replay.matched) };
}
