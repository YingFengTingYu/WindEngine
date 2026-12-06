import test from 'node:test';
import assert from 'node:assert/strict';
import { createInputSurface } from './input-surface.mjs';

test('native text edits retain complete surrogate pairs at both ends of the diff', t => {
    const edits = [];
    const { surface, input } = createInputSurface(t, {
        async invokeMethodAsync(name, ...args) { if (name === 'DispatchTextEdit') edits.push(args); },
    });

    for (const [oldText, newText, caret, expected] of [
        ['A😀Z', 'A😁Z', 3, [1, 3, '😁', 3, 3]],
        ['A😀Z', 'A\u{1FE00}Z', 3, [1, 3, '\u{1FE00}', 3, 3]],
        ['A😀🦄Z', 'A😁\u{1FD84}Z', 5, [1, 5, '😁\u{1FD84}', 5, 5]],
        ['A👍🏻Z', 'A👍🏽Z', 5, [3, 5, '🏽', 5, 5]],
        ['A😀Z', 'AZ', 1, [1, 3, '', 1, 1]],
    ]) {
        surface.setTextInputEnabled(true, { text: oldText, selectionAnchor: 1, selectionCaret: 1, multiline: true });
        input.value = newText;
        input.setSelectionRange(caret, caret, 'forward');
        input.dispatchEvent(new Event('input'));
        assert.deepEqual(edits.splice(0), [expected]);
    }
});
