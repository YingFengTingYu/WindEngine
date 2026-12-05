import test from 'node:test';
import assert from 'node:assert/strict';
import { createNotifications } from '../../src/platforms/WindEngine.Platforms.Web/web/wind-notifications.mjs';

test('replacing, cancelling and clicking pending browser reminders', async t => {
    t.mock.timers.enable({ apis: ['Date', 'setTimeout'], now: 1000 });
    const shown = [], clicked = [];
    class Notice {
        static permission = 'granted';
        static async requestPermission() { return this.permission; }
        constructor(title, options) { this.title = title; this.options = options; shown.push(this); }
        close() {}
    }
    globalThis.Notification = Notice;
    globalThis.isSecureContext = true;
    globalThis.location = new URL('https://example.test/game');
    globalThis.window = { focus() {} };
    const service = createNotifications('test', payload => clicked.push(payload));
    const plan = (id, due) => JSON.stringify([{ id, due, title: id, body: 'body', payload: 'tile/2' }]);
    assert.equal(await service.request(), 1);
    service.replace(plan('old', 2000));
    service.replace(plan('current', 3000));
    t.mock.timers.tick(2000);
    assert.deepEqual(shown.map(n => n.title), ['current']);
    shown[0].onclick();
    assert.deepEqual(clicked, ['tile/2']);
    service.replace(plan('cancelled', 5000));
    service.replace('[]');
    t.mock.timers.tick(3000);
    assert.equal(shown.length, 1);
    Notice.permission = 'denied';
    assert.equal(service.replace(plan('denied', 8000)), false);
    assert.equal(await service.request(), 0);
    service.dispose();
});
