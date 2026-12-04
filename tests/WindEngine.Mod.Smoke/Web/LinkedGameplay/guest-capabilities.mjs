const stages = [
    ['Idle', 0], ['Base game', 11], ['+ Lua', 14], ['+ JavaScript', 28], ['+ C# DLL', 34],
    ['Reject corrupt ZIP', 34], ['Reload C# DLL', 39], ['Reload Lua', 41], ['Unload JavaScript', 26],
    ['Unload C# DLL', 15], ['Unload Lua', 11], ['Deny ungranted API', 11], ['Resume base game', 11]
];

function transcript(text) {
    return text.replace(/\r\n/g, '\n').trimEnd();
}

export async function runGuestCapabilities(player, fixture, loadPinned) {
    const files = new Map(fixture.files.map(file => [file.file, file]));
    const load = name => {
        const file = files.get(`guest-capabilities/${name}`);
        if (!file) throw Error(`Missing guest capability asset ${name}.`);
        return loadPinned(file);
    };
    const decoder = new TextDecoder();
    const text = async name => decoder.decode(await load(name));
    const scripts = await Promise.all(['bonus.lua', 'bonus-v2.lua', 'round.js', 'ungranted.js'].map(text));
    const [guest, library, initial, corrupt, replacement, contracts, expectedGame, expectedContracts] = await Promise.all([
        load('SharpZipRules.dll'), load('ICSharpCode.SharpZipLib.dll'), load('initial.zip'), load('corrupt.zip'),
        load('replacement.zip'), load('GuestContracts.dll'), text('sharpzip.txt'), text('guest-contracts.txt')
    ]);

    const frames = [];
    player.presentCoinGameFrame = (stage, pixels, width, height) => {
        const expected = stages[frames.length];
        if (!expected || stage !== expected[0] || width < 60 || height < 7 || pixels.length !== width * height) {
            throw Error(`${stage}: unexpected browser framebuffer.`);
        }
        const [ , award] = expected;
        const start = 6 * width + 4;
        for (let x = 0; x < 56; x++) {
            const color = x < award ? 0xff51d59c : 0xff19263c;
            if ((pixels[start + x] >>> 0) !== color) throw Error(`${stage}: award pixel ${x} differs.`);
        }
        frames.push({ stage, award });
    };

    const game = transcript(player.runSharpZipCoinGame(...scripts, guest, library, initial, corrupt, replacement));
    if (frames.length !== stages.length || game !== transcript(expectedGame)) {
        throw Error(`SharpZip game differs from the Windows player.\n${game}`);
    }
    const guestLog = transcript(player.runGuestVarargsAndLoadContexts(contracts));
    if (guestLog !== transcript(expectedContracts)) {
        throw Error(`Guest varargs and load contexts differ from the Windows player.\n${guestLog}`);
    }
    return { matched: true, sharpZip: { frames, game }, guestContracts: guestLog.split('\n') };
}
