// The page API and the persistent cache always see the original WindEngine bundle.
// The optional copy list concerns only the bytes transported over HTTP.
export function transferLength(length, copies) {
    if (!copies) return length;
    if (copies.length % 3) throw new Error('Incomplete Toy bundle copy list');
    let cursor = 0, transfer = length;
    for (let i = 0; i < copies.length; i += 3) {
        const at = copies[i], from = copies[i + 1], size = copies[i + 2];
        if (!Number.isSafeInteger(at) || !Number.isSafeInteger(from) || !Number.isSafeInteger(size) ||
            from < 0 || size <= 0 || at < cursor || from + size > at || at + size > length)
            throw new Error('Invalid Toy bundle copy range');
        cursor = at + size;
        transfer -= size;
    }
    return transfer;
}

// Copy only already reconstructed ranges. The caller verifies the original SHA-256 before use.
export function restoreBlocks(literals, length, copies) {
    if (literals.length !== transferLength(length, copies)) throw new Error('Incomplete Toy bundle');
    const bytes = new Uint8Array(length);
    let source = 0, cursor = 0;
    for (let i = 0; i < copies.length; i += 3) {
        const at = copies[i], from = copies[i + 1], size = copies[i + 2];
        const count = at - cursor;
        bytes.set(literals.subarray(source, source + count), cursor);
        source += count;
        bytes.copyWithin(at, from, from + size);
        cursor = at + size;
    }
    bytes.set(literals.subarray(source), cursor);
    return bytes;
}
