import test from 'node:test';
import assert from 'node:assert/strict';
import { createInputSurface } from './input-surface.mjs';

test('native text edits retain complete surrogate pairs at both ends of the diff', t => {
    const edits = [];
    const { surface, input } = createInputSurface(t, {
        invokeMethod(name, ...args) { if (name === 'DispatchTextEdit') edits.push(args); },
        async invokeMethodAsync() {},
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

test('consecutive native input events each start from the last accepted text', t => {
    let state = { text: 'A', selectionAnchor: 1, selectionCaret: 1, maxLength: 3, multiline: true };
    const edits = [];
    function invoke(name, ...args) {
        if (name === 'DispatchTextEdit') {
            edits.push(args);
            const [start, end, insert, selectionAnchor, selectionCaret] = args;
            const text = state.text.slice(0, start) + insert + state.text.slice(end);
            if (text.length <= state.maxLength) state = { ...state, text, selectionAnchor, selectionCaret };
            return state;
        }
        if (name === 'DispatchTextSelection') {
            state = { ...state, selectionAnchor: args[0], selectionCaret: args[1] };
            return state;
        }
    }
    const { surface, input } = createInputSurface(t, {
        invokeMethod: invoke,
        async invokeMethodAsync(...args) { return invoke(...args); },
    });
    surface.setTextInputEnabled(true, state);

    function inputText(text, offset = text.length) {
        input.value = text;
        input.setSelectionRange(offset, offset, 'forward');
        input.dispatchEvent(new Event('input'));
    }

    inputText('AB');
    inputText('ABC');
    assert.deepEqual(edits.splice(0), [[1, 1, 'B', 2, 2], [2, 2, 'C', 3, 3]]);
    assert.equal(state.text, 'ABC');

    input.setSelectionRange(2, 3, 'backward');
    input.dispatchEvent(new Event('select'));
    inputText('AB😀');
    assert.equal(input.value, 'ABC');
    assert.deepEqual([input.selectionStart, input.selectionEnd, input.selectionDirection], [2, 3, 'backward']);
    inputText('ABÉ');
    assert.deepEqual(edits, [[2, 3, '😀', 4, 4], [2, 3, 'É', 3, 3]]);
    assert.equal(state.text, 'ABÉ');
});

test('an accepted edit never overwrites the replacement editor', t => {
    const first = { text: 'first', selectionAnchor: 5, selectionCaret: 5 };
    const second = { text: 'second', selectionAnchor: 6, selectionCaret: 6 };
    function invoke(name) {
        if (name !== 'DispatchTextEdit') return;
        surface.setTextInputEnabled(false, first);
        surface.setTextInputEnabled(true, second);
        return { ...first, text: 'first!' };
    }
    const { surface, input } = createInputSurface(t, {
        invokeMethod: invoke,
        async invokeMethodAsync(...args) { return invoke(...args); },
    });
    surface.setTextInputEnabled(true, first);
    input.value = 'first!';
    input.setSelectionRange(6, 6, 'forward');
    input.dispatchEvent(new Event('input'));
    assert.equal(input.value, 'second');
    assert.equal(input.selectionEnd, 6);
});
