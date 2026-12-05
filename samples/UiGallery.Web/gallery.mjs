import { defaultDemo, demos } from './demos.mjs';

const find = (id) => document.getElementById(id);
const canvas = find('canvas');
const navigation = find('demo-nav');
const log = find('event-log');
const filter = find('filter');
const copy = find('copy-code');
const reset = find('reset-demo');
const runtime = find('runtime-status');
const stage = find('preview-stage');
const demoById = new Map(demos.map((demo) => [demo.id, demo]));
const groups = ['基础输入', '布局与数据', '显示与交互'];
let bridge;
let activeDemo;
let copyTimer;

function renderNavigation() {
    const query = filter.value.trim().toLocaleLowerCase();
    const matches = demos.filter((demo) => [demo.title, demo.description, ...demo.types].join(' ').toLocaleLowerCase().includes(query));
    navigation.replaceChildren();
    find('no-results').hidden = matches.length !== 0;
    for (const group of groups) {
        const entries = matches.filter((demo) => demo.group === group);
        if (entries.length === 0) continue;
        const section = document.createElement('section');
        section.className = 'nav-group';
        const heading = document.createElement('h3');
        heading.textContent = group;
        const list = document.createElement('ul');
        for (const demo of entries) {
            const item = document.createElement('li');
            const link = document.createElement('a');
            link.href = `#${demo.id}`;
            link.textContent = demo.title;
            if (demo.id === activeDemo?.id) link.setAttribute('aria-current', 'page');
            item.append(link);
            list.append(item);
        }
        section.append(heading, list);
        navigation.append(section);
    }
}

function clearEvents() {
    find('empty-log').hidden = false;
    log.replaceChildren();
}

function renderDemo() {
    const demo = demoById.get(location.hash.slice(1)) ?? demoById.get(defaultDemo);
    if (activeDemo?.id === demo.id) return;
    activeDemo = demo;
    find('demo-title').textContent = demo.title;
    find('demo-description').textContent = demo.description;
    find('demo-hint').textContent = demo.hint;
    find('demo-code').textContent = demo.code;
    find('demo-types').replaceChildren(...demo.types.map((type) => {
        const item = document.createElement('li');
        item.textContent = type;
        return item;
    }));
    renderNavigation();
    clearEvents();
    stage.setAttribute('aria-busy', 'true');
    bridge?.selectDemo(demo.id);
}

function receiveReady(id) {
    if (activeDemo.id === id) {
        stage.setAttribute('aria-busy', 'false');
        find('stage-message').hidden = true;
    }
}

function receiveEvent(control, value) {
    find('empty-log').hidden = true;
    const row = document.createElement('li');
    const label = document.createElement('strong');
    label.textContent = control;
    row.append(label, document.createTextNode(value));
    log.prepend(row);
    if (log.children.length > 5) log.lastElementChild.remove();
}

reset.addEventListener('click', () => {
    clearEvents();
    stage.setAttribute('aria-busy', 'true');
    bridge.selectDemo(activeDemo.id);
});
copy.addEventListener('click', async () => {
    clearTimeout(copyTimer);
    try {
        await navigator.clipboard.writeText(activeDemo.code);
        copy.textContent = '已复制';
    } catch {
        const range = document.createRange();
        range.selectNodeContents(find('demo-code'));
        const selection = window.getSelection();
        selection.removeAllRanges();
        selection.addRange(range);
        copy.textContent = '已选中';
    }
    copyTimer = setTimeout(() => { copy.textContent = '复制'; }, 1500);
});
filter.addEventListener('input', renderNavigation);
find('retry').addEventListener('click', () => location.reload());
window.addEventListener('hashchange', renderDemo);
renderDemo();

try {
    const { startBrowserGame } = await import('./wind/wind-start.mjs');
    await startBrowserGame({
        canvas,
        configure({ bindings }) {
            bridge = bindings.GalleryExports;
            bridge.report = receiveEvent;
            bridge.ready = receiveReady;
            return () => { bridge = undefined; };
        },
    });
    bridge.selectDemo(activeDemo.id);
    reset.disabled = false;
    runtime.dataset.state = 'ready';
    runtime.textContent = 'WebAssembly 已就绪';
} catch (error) {
    stage.setAttribute('aria-busy', 'false');
    find('spinner').hidden = true;
    find('stage-status').textContent = `无法启动预览：${error.message ?? error}`;
    find('retry').hidden = false;
    runtime.dataset.state = 'error';
    runtime.textContent = 'WebAssembly 启动失败';
    console.error(error);
}
