import { abilityAccessCtrl, common, Want } from '@kit.AbilityKit';
import { fileIo, picker } from '@kit.CoreFileKit';
import { reminderAgentManager } from '@kit.BackgroundTasksKit';
import { notificationManager } from '@kit.NotificationKit';
import { UIContext } from '@kit.ArkUI';

interface LocalReminder {
    id: string;
    due: number;
    title: string;
    body: string;
    payload: string;
}

const reminderGroup: string = 'windengine.local';
let reminderUpdates: Promise<string> = Promise.resolve('');

interface InteractionRequest {
    id: number;
    kind: string;
    value: string;
    details: string;
}

export class WindInteraction {
    private disposed: boolean = false;
    private readonly context: common.UIAbilityContext;
    private readonly ui: UIContext;
    private readonly complete: (id: number, value: string, error: string) => void;

    constructor(
        ui: UIContext,
        complete: (id: number, value: string, error: string) => void,
    ) {
        this.ui = ui;
        this.complete = complete;
        this.context = ui.getHostContext() as common.UIAbilityContext;
    }

    dispose(): void {
        this.disposed = true;
    }

    finishNotifications(payload: string): void {
        const request = JSON.parse(payload) as InteractionRequest;
        if (request.kind === 'notifications') void this.run(request).catch((): void => {});
    }

    begin(payload: string): void {
        const request = JSON.parse(payload) as InteractionRequest;
        this.run(request).then((value: string) => {
            if (!this.disposed) this.complete(request.id, value, '');
        }).catch((error: Error) => {
            if (!this.disposed) this.complete(request.id, '', error.message || 'System interaction failed.');
        });
    }

    private async run(request: InteractionRequest): Promise<string> {
        const context = this.context;
        if (request.kind === 'notificationPermission') {
            await notificationManager.requestEnableNotification(context);
            return await notificationManager.isNotificationEnabled() ? 'ok' : '';
        }
        if (request.kind === 'notifications') {
            const items = JSON.parse(request.value) as LocalReminder[];
            const update = reminderUpdates.then(() => this.replaceNotifications(context, items));
            reminderUpdates = update.catch((): string => '');
            return update;
        }
        if (request.kind === 'microphone') {
            const permission = await abilityAccessCtrl.createAtManager().requestPermissionsFromUser(context, ['ohos.permission.MICROPHONE']);
            return permission.authResults[0] === 0 ? 'ok' : '';
        }
        if (request.kind === 'url') {
            const want: Want = {
                action: 'ohos.want.action.viewData',
                entities: ['entity.system.browsable'],
                uri: request.value,
            };
            try {
                await context.startAbility(want);
                return 'ok';
            } catch {
                return '';
            }
        }
        if (request.kind === 'error') {
            await this.ui.getPromptAction().showDialog({
                title: request.value,
                message: request.details,
                buttons: [{ text: 'OK', color: '#000000' }],
            });
            return 'ok';
        }

        const documentPicker = new picker.DocumentViewPicker(context);
        if (request.kind === 'pick') {
            const options = new picker.DocumentSelectOptions();
            options.maxSelectNumber = 1;
            const uris = await documentPicker.select(options);
            if (this.disposed || uris.length === 0) return '';
            const name = await this.copyFile(uris[0], request.value, fileIo.OpenMode.CREATE | fileIo.OpenMode.TRUNC);
            if (this.disposed) await fileIo.unlink(request.value);
            return name;
        }
        const options = new picker.DocumentSaveOptions();
        options.newFileNames = [request.details];
        const uris = await documentPicker.save(options);
        if (this.disposed || uris.length === 0) return '';
        await this.copyFile(request.value, uris[0], fileIo.OpenMode.TRUNC);
        return 'ok';
    }

    private async replaceNotifications(context: common.UIAbilityContext, items: LocalReminder[]): Promise<string> {
        for (const previous of await reminderAgentManager.getAllValidReminders()) {
            if (previous.reminderReq.groupId === reminderGroup)
                await reminderAgentManager.cancelReminder(previous.reminderId);
        }
        if (items.length === 0) return 'ok';
        if (!await notificationManager.isNotificationEnabled()) return '';
        const added: number[] = [];
        try {
            for (const item of items) {
                const seconds = Math.ceil((item.due - Date.now()) / 1000);
                if (seconds <= 0) continue;
                const parameters: Record<string, Object> = { 'windNotification': item.payload };
                const wantAgent: reminderAgentManager.WantAgent = {
                    pkgName: context.abilityInfo.bundleName,
                    abilityName: context.abilityInfo.name,
                    parameters: parameters,
                };
                const request: reminderAgentManager.ReminderRequestTimer = {
                    reminderType: reminderAgentManager.ReminderType.REMINDER_TYPE_TIMER,
                    triggerTimeInSeconds: seconds, title: item.title, content: item.body,
                    groupId: reminderGroup, notificationId: 0x57450000 + added.length,
                    wantAgent: wantAgent,
                };
                added.push(await reminderAgentManager.publishReminder(request));
            }
        } catch (error) {
            for (const id of added) await reminderAgentManager.cancelReminder(id);
            throw new Error((error as Error).message);
        }
        return 'ok';
    }

    private async copyFile(source: string, destination: string, flags: number): Promise<string> {
        const input = await fileIo.open(source, fileIo.OpenMode.READ_ONLY);
        try {
            const output = await fileIo.open(destination, fileIo.OpenMode.READ_WRITE | flags);
            try {
                await fileIo.copyFile(input.fd, output.fd);
                return input.name;
            } finally {
                await fileIo.close(output);
            }
        } finally {
            await fileIo.close(input);
        }
    }
}
