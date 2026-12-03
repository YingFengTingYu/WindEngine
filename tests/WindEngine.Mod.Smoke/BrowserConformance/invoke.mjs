// The fourth-release runner sends a base64 string and uses the legacy three-image export.
export function bindReplay(player, batch) {
    if (batch.every(([, value]) => typeof value === 'string')) {
        if (typeof player.runConformance !== 'function') throw Error('Missing runConformance export.');
        return { invoke: (name, value, adapter, guest, common) => player.runConformance(adapter, guest, common) };
    }
    if (!batch.every(([name, value]) => value && ['default', 'upstream-contracts'].includes(value.profile) && value.selector === name))
        throw Error('Invalid configured replay batch.');
    if (typeof player.runExternalCoreClrContract !== 'function' || typeof player.getExternalCoreClrPlayerVersion !== 'function')
        throw Error('Published player lacks the opt-in external CoreCLR exports.');
    const playerVersion = player.getExternalCoreClrPlayerVersion();
    if (!playerVersion || typeof playerVersion !== 'string') throw Error('Missing runtime player version.');
    return {
        playerVersion,
        invoke(name, value, adapter, guest, common) {
            const result = player.runExternalCoreClrContract(adapter, guest, common, value.suite, name,
                value.profile, value.adapterSha256, value.guestSha256);
            if (result === 'passed') return;
            const marker = 'expected-default:' + value.setting + '\n';
            if (value.profile === 'default' && value.setting !== '-' && typeof result === 'string' &&
                    result.startsWith(marker) && result.length > marker.length)
                return {status: 'expected-default', diagnostic: result.slice(marker.length)};
            throw Error('Unexpected contract return: ' + result);
        }
    };
}
