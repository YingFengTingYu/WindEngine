export async function runHookCapabilities(player, fixture, loadPinned) {
    const [referenceDll, initialDll, replacementDll, mismatchDll] = await Promise.all(fixture.files.map(loadPinned));
    const referenceResult = player.runHookReferences(referenceDll);
    const structureResult = player.runHookStructures(initialDll, replacementDll, mismatchDll);
    player.beginHookResultReplay(referenceDll);
    // The published game keeps both managed results pending across event-loop turns.
    await new Promise(resolve => setTimeout(resolve, 0));
    const asyncResult = player.completeHookResultReplay();
    const expected = {
        referenceResult: '1343,1343,host-lua-dll-js|1116|36028797018963969|11,js|30,30,reloaded',
        structureResult: '1123,2123,2123|3',
        asyncResult: '108,60,2'
    };
    return { referenceResult, structureResult, asyncResult, expected,
        matched: referenceResult === expected.referenceResult && structureResult === expected.structureResult && asyncResult === expected.asyncResult };
}
