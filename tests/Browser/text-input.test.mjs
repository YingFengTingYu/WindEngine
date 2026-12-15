import test from 'node:test';
import assert from 'node:assert/strict';
import { createInputSurface } from './input-surface.mjs';

test('secure fields use the native password element and discard stale plain-editor input', t => {
    const calls = [];
    const { surface, input, password } = createInputSurface(t, {
        invokeMethod(name, ...args) {
            calls.push([name, ...args]);
            return { text: 'pass!', selectionAnchor: 5, selectionCaret: 5 };
        },
        async invokeMethodAsync() {},
    }, { ontouchstart: null });
    surface.setTextInputEnabled(true, { text: 'old', inputMode: 'email', autoCorrect: 0, enterKeyHint: 'next' });
    assert.equal(input.inputMode, 'email');
    assert.equal(input.enterKeyHint, 'next');
    assert.equal(input.attributes.get('autocorrect'), 'off');
    surface.setTextInputEnabled(true, { text: 'pass', secure: true, suggestions: 1 });
    assert.equal(input.value, '');
    assert.equal(password.type, 'password');
    assert.equal(password.value, 'pass');
    assert.equal(password.attributes.get('spellcheck'), 'false');
    assert.equal(password.dispatchEvent(new Event('copy', { cancelable: true })), false);
    input.dispatchEvent(new Event('input'));
    assert.deepEqual(calls, []);
    password.value = 'pass!';
    password.setSelectionRange(5, 5);
    password.dispatchEvent(new Event('input'));
    assert.deepEqual(calls, [['DispatchTextEdit', 4, 4, '!', 5, 5]]);
    assert.equal(input.value, '');
    surface.setTextInputEnabled(false);
    assert.equal(password.value, '');
    surface.setTextInputEnabled(true, { text: 'new' });
    assert.equal(input.attributes.has('autocorrect'), false);
    assert.equal(input.enterKeyHint, 'done');
});

test('a chat return key sends once while a notes field lets the textarea insert line breaks', t => {
    const events = [];
    const { surface, input } = createInputSurface(t, {
        async invokeMethodAsync(name, ...args) {
            if (name === 'DispatchTextInput') events.push(args);
        },
    }, { ontouchstart: null });
    const enter = () => Object.assign(new Event('beforeinput', { cancelable: true }), { inputType: 'insertLineBreak' });
    surface.setTextInputEnabled(true, { text: 'a', multiline: true, submitOnEnter: true, enterKeyHint: 'send' });
    assert.equal(input.enterKeyHint, 'send');
    assert.equal(input.dispatchEvent(enter()), false);
    surface.setTextInputEnabled(true, { text: 'a', multiline: true });
    assert.equal(input.dispatchEvent(enter()), true);
    assert.deepEqual(events, [['\r']]);
});

test('a dismissed keyboard only reopens for a primary press on the active editor', t => {
    const hits = [];
    const touches = [];
    const { surface, input, window, canvas } = createInputSurface(t, {
        invokeMethod(name, x, y) {
            hits.push([name, x, y]);
            return x === 100 && y === 200;
        },
        async invokeMethodAsync(name, ...args) {
            if (name === 'UpdateTouchInput') touches.push(args);
        },
    });
    window.ontouchstart = null;
    window.setInterval = () => assert.fail('Focus must not be reclaimed by a timer');
    surface.audio.unlock = () => {};
    canvas.getBoundingClientRect = () => ({ left: 10, top: 20, width: 400, height: 300 });
    let focusCount = 0;
    input.focus = () => focusCount++;
    surface.setTextInputEnabled(true, { text: 'draft' });
    assert.equal(focusCount, 1);
    input.dispatchEvent(new Event('blur'));
    surface.setTextInputEnabled(true, { text: 'draft', selectionCaret: 2 });
    function tap(clientX, clientY, pointerType = 'touch', button = 0) {
        for (const type of ['pointerdown', 'pointerup']) {
            canvas.dispatchEvent(Object.assign(new Event(type), { pointerType, pointerId: 1, clientX, clientY, button }));
        }
    }
    tap(200, 120);
    assert.deepEqual(touches, [[1, 380, 200, 0], [1, 380, 200, 2]]);
    tap(60, 120, 'mouse', 2);
    assert.equal(focusCount, 1);
    tap(60, 120);
    assert.equal(focusCount, 2);
    assert.deepEqual(hits, [['HitTestFocusedTextInput', 380, 200], ['HitTestFocusedTextInput', 100, 200]]);
});

test('Android touchend cannot revive a dismissed keyboard when the textarea kept focus', t => {
    const keyboard = Object.assign(new EventTarget(), {
        boundingRect: { height: 0 },
        show() { shows++; },
    });
    let shows = 0;
    let refresh;
    t.mock.method(globalThis, 'navigator', () => ({ virtualKeyboard: keyboard }), { getter: true });
    const { surface, input, canvas } = createInputSurface(t, {
        invokeMethod: (name, x) => name === 'HitTestFocusedTextInput' && x === 100,
        async invokeMethodAsync() {},
    }, { ontouchstart: null, requestAnimationFrame(callback) { refresh = callback; return 0; } });
    surface.audio.unlock = () => {};
    for (const element of [canvas, input]) element.focus = () => { document.activeElement = element; };
    function tap(clientX) {
        for (const type of ['pointerdown', 'pointerup', 'touchend']) {
            canvas.dispatchEvent(Object.assign(new Event(type, { cancelable: true }),
                { pointerType: 'touch', pointerId: 1, clientX, clientY: 200, button: 0, isPrimary: true }));
        }
    }

    surface.setTextInputEnabled(true, { text: 'draft', selectionCaret: 3, selectionAnchor: 3 });
    keyboard.boundingRect = { left: 0, right: 800, top: 400, bottom: 600, height: 200 };
    refresh();
    tap(300);
    assert.equal(document.activeElement, input, 'A visible keyboard stays available while interacting with the canvas');

    // Android Back can close the IME without a blur. The next tap may precede the pending animation frame.
    keyboard.boundingRect = { height: 0 };
    keyboard.dispatchEvent(new Event('geometrychange'));
    assert.equal(document.activeElement, input);
    tap(300);
    assert.equal(document.activeElement, canvas, 'Chromium must not see a focused editable on touchend');
    refresh();
    tap(300);
    assert.equal(shows, 1);
    tap(100);
    assert.equal(document.activeElement, input);
    assert.equal(shows, 2);
    assert.deepEqual([input.value, input.selectionStart, input.selectionEnd], ['draft', 3, 3]);
});

test('keyboard coverage follows the visible canvas in drawable pixels across editor switches', t => {
    const heights = [];
    const viewport = Object.assign(new EventTarget(), { scale: 1, offsetTop: 20, height: 250 });
    const keyboard = Object.assign(new EventTarget(), { boundingRect: { height: 0 } });
    t.mock.method(globalThis, 'navigator', () => ({ virtualKeyboard: keyboard }), { getter: true });
    let refresh;
    const { surface, canvas, window } = createInputSurface(t, {
        async invokeMethodAsync(name, height) {
            if (name === 'UpdateTextInputOcclusion') heights.push(height);
        },
    }, {
        ontouchstart: null, innerHeight: 400, visualViewport: viewport,
        requestAnimationFrame(callback) { refresh = callback; return 0; },
    });
    canvas.getBoundingClientRect = () => ({ left: 0, right: 400, width: 400, top: 50, bottom: 350, height: 300 });
    const frame = () => {
        const run = refresh;
        refresh = null;
        run();
    };
    frame();
    assert.deepEqual(heights, []);
    surface.setTextInputEnabled(true, { text: 'first' });
    frame();
    viewport.offsetTop = 30;
    viewport.dispatchEvent(new Event('scroll'));
    frame();
    surface.setTextInputEnabled(false);
    surface.setTextInputEnabled(true, { text: 'next' });
    frame();
    assert.deepEqual(heights, [160, 140, 140]);

    viewport.scale = 2;
    viewport.dispatchEvent(new Event('resize'));
    frame();
    assert.equal(heights.at(-1), 0, 'Pinch zoom is not keyboard coverage');
    viewport.scale = 1;
    document.documentElement.clientHeight = viewport.height;
    window.innerHeight = viewport.height + 15;
    viewport.dispatchEvent(new Event('resize'));
    frame();
    assert.equal(heights.at(-1), 0, 'Horizontal scrollbars and an overflowing canvas do not indicate a keyboard');
    delete window.ontouchstart;
    keyboard.boundingRect = { left: 0, right: 400, top: 260, bottom: 400, height: 140 };
    keyboard.dispatchEvent(new Event('geometrychange'));
    frame();
    assert.equal(heights.at(-1), 180, 'Explicit keyboard geometry works independently of touch detection');
    keyboard.boundingRect = { height: 0 };
    keyboard.dispatchEvent(new Event('geometrychange'));
    frame();
    assert.deepEqual(heights, [160, 140, 140, 0, 180, 0]);
});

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

function createCompositionSurface(t) {
    let state = { text: '', selectionAnchor: 0, selectionCaret: 0 };
    const events = [];
    const timers = [];
    const { surface, input, window } = createInputSurface(t, {
        async invokeMethodAsync(method, text) {
            if (method !== 'DispatchTextComposition') return;
            events.push(['composition', text]);
            // Preedit geometry updates can synchronously send committed text back to JS.
            surface.setTextInputEnabled(true, state);
        },
        invokeMethod(method, start, end, text, selectionAnchor, selectionCaret) {
            if (method === 'DispatchTextEdit') {
                state = {
                    text: state.text.slice(0, start) + text + state.text.slice(end),
                    selectionAnchor,
                    selectionCaret,
                };
                events.push(['edit', state.text, state.selectionCaret]);
            }
            return state;
        },
    });
    window.ontouchstart = null;
    window.setTimeout = callback => timers.push(callback);
    surface.setTextInputEnabled(true, state);
    function emit(type, properties = {}) {
        input.dispatchEvent(Object.assign(new Event(type), properties));
    }
    function write(text, options) {
        input.value = text;
        input.setSelectionRange(text.length, text.length, 'forward');
        if (options) emit('input', options);
    }
    return {
        emit, write, input, events, flush: () => timers.splice(0).forEach(callback => callback()),
        refresh: () => surface.setTextInputEnabled(true, state),
        switchEditor() {
            surface.setTextInputEnabled(false, state);
            state = { text: 'next editor', selectionAnchor: 11, selectionCaret: 11 };
            surface.setTextInputEnabled(true, state);
        },
    };
}

for (const timing of ['before', 'after']) {
    test(`touch IME commits text and caret when final input is ${timing} compositionend`, t => {
        const { emit, write, input, refresh, events, flush } = createCompositionSurface(t);
        emit('compositionstart');
        write('ca', { isComposing: true });
        emit('compositionupdate', { data: 'ca' });
        if (timing === 'before') write('cat', { isComposing: true });
        emit('compositionend', { data: 'cat' });
        // A managed layout update before the final reconciliation must not reset the DOM.
        refresh();
        if (timing === 'after') write('cat', { isComposing: false });
        flush();
        assert.deepEqual(events, [['composition', ''], ['composition', 'ca'], ['edit', 'cat', 3], ['composition', '']]);
        assert.deepEqual([input.value, input.selectionStart, input.selectionEnd], ['cat', 3, 3]);
    });
}

test('a pending touch IME end cannot write into a replacement editor', t => {
    const { emit, write, input, events, flush, switchEditor } = createCompositionSurface(t);
    emit('compositionstart');
    write('cat', { isComposing: true });
    emit('compositionend', { data: 'cat' });
    switchEditor();
    events.length = 0;
    flush();
    assert.deepEqual(events, []);
    assert.deepEqual([input.value, input.selectionStart, input.selectionEnd], ['next editor', 11, 11]);
});

test('a new touch composition drains the previous commit and invalidates its timer', t => {
    const { emit, write, input, events, flush } = createCompositionSurface(t);
    emit('compositionstart');
    write('cat', { isComposing: true });
    emit('compositionend', { data: 'cat' });
    emit('compositionstart');
    write('cats', { isComposing: true });
    emit('compositionupdate', { data: 's' });
    flush();
    assert.deepEqual(events, [['composition', ''], ['edit', 'cat', 3], ['composition', ''], ['composition', ''], ['composition', 's']]);
    assert.deepEqual([input.value, input.selectionEnd], ['cats', 4]);
});

test('the touch textarea stays invisible but retains a layout box for native selection', t => {
    const { surface, input, window } = createInputSurface(t, {
        invokeMethod() {}, async invokeMethodAsync() {},
    });
    window.ontouchstart = null;
    surface.setTextInputEnabled(true, { text: '', selectionAnchor: 0, selectionCaret: 0 });
    assert.equal(input.style.display, 'block');
    assert.ok(parseFloat(input.style.width) > 0 && parseFloat(input.style.height) > 0);
    assert.equal(input.style.opacity, '0');
    assert.equal(input.style.pointerEvents, 'none');
});

test('reopening a committed word sends its original replacement range throughout composition', t => {
    const calls = [];
    const { surface, input, window } = createInputSurface(t, {
        invokeMethod() {},
        async invokeMethodAsync(method, ...args) { calls.push([method, ...args]); },
    });
    window.ontouchstart = null;
    surface.setTextInputEnabled(true, { text: 'say she now', selectionAnchor: 7, selectionCaret: 7 });
    // The IME selects the old text without a separately processed select event.
    // It already removed the following delimiter in its native textarea.
    input.value = 'say she';
    input.setSelectionRange(4, 7, 'forward');
    input.dispatchEvent(new Event('compositionstart'));
    input.dispatchEvent(Object.assign(new Event('compositionupdate'), { data: 'she' }));
    input.value = 'say s now';
    input.setSelectionRange(5, 5, 'forward');
    input.dispatchEvent(Object.assign(new Event('compositionupdate'), { data: 's' }));
    assert.deepEqual(calls.filter(call => call[0] === 'DispatchTextCompositionRange'), [
        ['DispatchTextCompositionRange', 'she', 3, 0, 4, 7],
        ['DispatchTextCompositionRange', 's', 1, 0, 4, 7],
    ]);
});

for (const [name, before, after, expected] of [
    ['backspace reopens the word while removing its trailing space', 'she ', 'she', [0, 4]],
    ['backspace removed the space before the word reopens', 'she', 'she', [0, 3]],
    ['typing a repeated word really inserts at the caret', 'she', 'sheshe', [3, 3]],
]) {
    test(`touch IME without an exposed selection: ${name}`, t => {
        const calls = [];
        const timers = [];
        const { surface, input, window } = createInputSurface(t, {
            invokeMethod() {},
            async invokeMethodAsync(method, ...args) { if (method.startsWith('DispatchText')) calls.push([method, ...args]); },
        });
        window.ontouchstart = null;
        window.setTimeout = callback => timers.push(callback);
        surface.setTextInputEnabled(true, { text: before, selectionAnchor: before.length, selectionCaret: before.length });
        const emit = (type, properties) => input.dispatchEvent(Object.assign(new Event(type), properties));
        emit('compositionstart');
        emit('compositionupdate', { data: 'she' });
        assert.deepEqual(calls.splice(0), [['DispatchTextComposition', '', 0, 0]]);
        input.value = after;
        input.setSelectionRange(after.length, after.length, 'forward');
        emit('input', { inputType: 'insertCompositionText', isComposing: true });
        emit('compositionupdate', { data: 'sh' });
        timers.forEach(callback => callback());
        assert.deepEqual(calls, [
            ['DispatchTextCompositionRange', 'she', 3, 0, ...expected],
            ['DispatchTextCompositionRange', 'sh', 2, 0, ...expected],
        ]);
    });
}

for (const [before, after] of [['she ', 'she'], ['she', 'sh']]) {
    test(`Android Backspace can reopen "${after}" without a composing input event`, t => {
        let state = { text: before, selectionAnchor: before.length, selectionCaret: before.length };
        const calls = [];
        const timers = [];
        const { surface, input, window } = createInputSurface(t, {
            invokeMethod(method, start, end, text, selectionAnchor, selectionCaret) {
                if (method === 'DispatchTextEdit') {
                    state = { text: state.text.slice(0, start) + text + state.text.slice(end), selectionAnchor, selectionCaret };
                }
                return state;
            },
            async invokeMethodAsync(method, ...args) {
                if (method.startsWith('DispatchTextComposition')) calls.push([method, ...args]);
            },
        });
        window.ontouchstart = null;
        window.setTimeout = callback => timers.push(callback);
        surface.setTextInputEnabled(true, state);
        const emit = (type, properties) => input.dispatchEvent(Object.assign(new Event(type), properties));

        // From Xiaomi Edge: native Backspace updates committed text, then the
        // keyboard reopens the remaining word with a collapsed caret and no input.
        emit('keydown', { key: 'Unidentified', keyCode: 229 });
        input.value = after;
        input.setSelectionRange(after.length, after.length, 'forward');
        emit('input', { inputType: 'deleteContentBackward', isComposing: false });
        emit('keyup', { key: 'Unidentified', keyCode: 229 });
        emit('compositionstart');
        emit('compositionupdate', { data: after });
        timers.splice(0).forEach(callback => callback());
        assert.deepEqual(calls.splice(0), [
            ['DispatchTextComposition', '', 0, 0],
            ['DispatchTextCompositionRange', after, after.length, 0, 0, after.length],
        ]);
        assert.equal(state.text, after);
        // Subsequent real composing input, e.g. replace with a different word,
        // must still compute its own range.
        const replacement = 's';
        emit('compositionupdate', { data: replacement });
        input.value = replacement;
        input.setSelectionRange(1, 1, 'forward');
        emit('input', { inputType: 'insertCompositionText', isComposing: true });
        emit('compositionend');
        timers.splice(0).forEach(callback => callback());
        assert.deepEqual(calls, [
            ['DispatchTextCompositionRange', 's', 1, 0, 0, after.length],
            ['DispatchTextComposition', '', 0, 0],
        ]);
        assert.equal(state.text, replacement);
    });
}

for (const [multiline, next, expected] of [
    [false, 'she', ['DispatchTextCompositionRange', 'she', 3, 0, 0, 3]],
    [false, 'new', ['DispatchTextComposition', 'new', 3, 0]],
    [true, 'she', ['DispatchTextComposition', 'she', 3, 0]],
]) {
    test(`Android composing Enter: multiline=${multiline}, no-input preedit "${next}"`, t => {
        let state = { text: '', selectionAnchor: 0, selectionCaret: 0, multiline };
        const calls = [];
        const edits = [];
        const timers = [];
        const { surface, input, window } = createInputSurface(t, {
            invokeMethod(method, start, end, text, selectionAnchor, selectionCaret) {
                if (method === 'DispatchTextEdit') {
                    edits.push([start, end, text, selectionAnchor, selectionCaret]);
                    const accepted = multiline ? text : text.replaceAll('\n', '');
                    const caret = Math.min(selectionCaret, accepted.length);
                    state = { ...state, text: accepted, selectionAnchor: caret, selectionCaret: caret };
                }
                return state;
            },
            async invokeMethodAsync(method, ...args) { calls.push([method, ...args]); },
        });
        window.ontouchstart = null;
        window.setTimeout = callback => timers.push(callback);
        surface.setTextInputEnabled(true, state);
        const emit = (type, properties) => input.dispatchEvent(Object.assign(new Event(type), properties));
        const write = (value, type) => {
            input.value = value;
            input.setSelectionRange(value.length, value.length, 'forward');
            emit('input', { inputType: type, isComposing: true });
        };
        emit('compositionstart');
        emit('compositionupdate', { data: 'she' });
        write('she', 'insertCompositionText');
        emit('keydown', { key: 'Enter', isComposing: true });
        emit('beforeinput', { inputType: 'insertLineBreak', isComposing: false });
        write('she\n', 'insertCompositionText');
        emit('keyup', { key: 'Enter', isComposing: true });
        emit('compositionend', { data: 'she' });
        timers.splice(0).forEach(callback => callback());

        emit('compositionstart');
        emit('compositionupdate', { data: next });
        timers.splice(0).forEach(callback => callback());
        assert.deepEqual(calls.at(-1), expected);
        assert.deepEqual(edits, [[0, 0, 'she\n', 4, 4]]);
        assert.equal(state.text, multiline ? 'she\n' : 'she');
    });
}
