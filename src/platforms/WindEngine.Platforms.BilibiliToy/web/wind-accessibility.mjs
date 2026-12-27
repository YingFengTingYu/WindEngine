// The canvas keeps its pointer and gamepad paths. Screen readers browse these native DOM elements.
export function createBrowserAccessibility(canvas, perform) {
    const document = canvas.ownerDocument;
    const root = document.createElement('div');
    root.dataset.windAccessibility = '';
    root.style.cssText = 'position:absolute;width:1px;height:1px;overflow:hidden;clip-path:inset(50%);white-space:nowrap';
    canvas.after(root);
    const elements = new Map();

    function type(node) {
        if (node.role === 'TextInput') return 'input';
        if (node.role === 'Slider' && node.number !== undefined) return 'range';
        if (node.toggle) return 'checkbox';
        if (node.role === 'Link' && node.invoke) return 'a';
        if (node.invoke) return 'button';
        if (node.role === 'Text') return 'span';
        return 'div';
    }

    function create(node, tag) {
        const element = document.createElement(tag === 'range' || tag === 'checkbox' ? 'input' : tag);
        if (tag === 'input') element.type = node.password ? 'password' : 'text';
        if (tag === 'range' || tag === 'checkbox') element.type = tag;
        if (tag === 'button') element.type = 'button';
        if (tag === 'a') element.href = '#';
        const act = (action, value = 0, text = '') => perform(node.id, action, value, text);
        element.addEventListener('focus', () => {
            act('focus');
            act('scroll');
        });
        if (tag === 'button') element.addEventListener('click', () => act('invoke'));
        if (tag === 'a') element.addEventListener('click', event => {
            event.preventDefault();
            act('invoke');
        });
        if (tag === 'checkbox') element.addEventListener('change', () => act('toggle'));
        if (tag === 'range') element.addEventListener('input', () => act('range', element.valueAsNumber));
        if (tag === 'input' && !node.password) {
            element.addEventListener('input', event => { if (!event.isComposing) act('text', 0, element.value); });
            element.addEventListener('compositionend', () => act('text', 0, element.value));
        }
        return { element, tag };
    }

    function attribute(element, key, value) {
        const next = value == null || value === '' ? null : String(value);
        if (element.getAttribute(key) === next) return;
        if (next === null) element.removeAttribute(key);
        else element.setAttribute(key, next);
    }

    function publish(json) {
        const nodes = JSON.parse(json);
        const visited = new Set();
        const tails = new Map();
        for (const node of nodes) {
            if (!node.parent) continue;
            const tag = type(node);
            let entry = elements.get(node.id);
            if (!entry || entry.tag !== tag || (tag === 'input' && (entry.element.type === 'password') !== node.password)) {
                entry?.element.remove();
                entry = create(node, tag);
                elements.set(node.id, entry);
            }
            const { element } = entry;
            const parent = elements.get(node.parent)?.element ?? root;
            const previous = tails.get(parent);
            const next = previous ? previous.nextElementSibling : parent.firstElementChild;
            if (element !== next) parent.insertBefore(element, next);
            tails.set(parent, element);
            visited.add(node.id);

            if (tag === 'span') {
                if (element.textContent !== (node.name ?? '')) element.textContent = node.name ?? '';
            } else {
                attribute(element, 'aria-label', node.name);
                attribute(element, 'aria-description', node.description);
                attribute(element, 'aria-disabled', node.enabled ? null : true);
            }
            if (tag === 'div') {
                const role = { Dialog: 'dialog', ProgressBar: 'progressbar', Item: 'group' }[node.role] ?? 'group';
                attribute(element, 'role', role);
                attribute(element, 'aria-modal', node.role === 'Dialog' ? true : null);
                attribute(element, 'aria-valuenow', node.number);
                attribute(element, 'aria-valuemin', node.min);
                attribute(element, 'aria-valuemax', node.max);
                attribute(element, 'aria-valuetext', node.value);
            } else if (tag === 'range') {
                element.min = node.min;
                element.max = node.max;
                element.step = node.step > 0 ? node.step : 'any';
                if (element.valueAsNumber !== node.number) element.valueAsNumber = node.number;
            } else if (tag === 'checkbox') {
                element.checked = node.checked === true;
            } else if (tag === 'input') {
                element.readOnly = node.password === true || node.readOnly === true;
                if (element !== document.activeElement && element.value !== (node.value ?? ''))
                    element.value = node.value ?? '';
            }
            if ('disabled' in element) element.disabled = !node.enabled;
            if (tag !== 'span') element.tabIndex = (node.enabled && (node.focusable || node.invoke)) ? 0 : -1;
        }
        for (const [id, entry] of elements) {
            if (visited.has(id)) continue;
            entry.element.remove();
            elements.delete(id);
        }
    }

    return { publish, dispose() { root.remove(); elements.clear(); } };
}
