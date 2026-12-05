import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { stripTypeScriptTypes } from 'node:module';
import { runInNewContext } from 'node:vm';

test('agent reminder replacement is scoped and forwards application data', async () => {
    const source = readFileSync(new URL('../../src/platforms/WindEngine.Platforms.OpenHarmony/arkts/WindInteraction.ets', import.meta.url), 'utf8')
        .replace(/^import .*;\r?\n/gm, '').replace(/^export /gm, '');
    const added = [], cancelled = [];
    const context = { notificationManager: { async isNotificationEnabled() { return true; } },
        reminderAgentManager: { ReminderType: { REMINDER_TYPE_TIMER: 0 },
            async getAllValidReminders() { return [{ reminderId: 2, reminderReq: { groupId: 'windengine.local' } },
                { reminderId: 3, reminderReq: { groupId: 'other' } }]; },
            async cancelReminder(id) { cancelled.push(id); },
            async publishReminder(request) { added.push(request); return 9; }
        } };
    const Controller = runInNewContext(stripTypeScriptTypes(source, { mode: 'transform' }) + '\nWindInteraction;', context);
    await new Promise((resolve, reject) => {
        const bridge = new Controller({ getHostContext: () => ({ abilityInfo: { bundleName: 'game', name: 'EntryAbility' } }) },
            (id, value, error) => error ? reject(new Error(error)) : resolve(value));
        bridge.begin(JSON.stringify({ id: 1, kind: 'notifications', value: JSON.stringify([
            { id: 'crop', due: Date.now() + 60000, title: 'title', body: 'body', payload: 'crop/1/2' }]) }));
    });
    assert.deepEqual(cancelled, [2]);
    assert.equal(added.length, 1);
    assert.equal(added[0].wantAgent.parameters.windNotification, 'crop/1/2');
    assert.ok(added[0].triggerTimeInSeconds > 0);
});
