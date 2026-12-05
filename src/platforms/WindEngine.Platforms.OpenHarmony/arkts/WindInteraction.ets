import { abilityAccessCtrl, common, Want } from '@kit.AbilityKit';
import { fileIo, picker } from '@kit.CoreFileKit';
import { UIContext } from '@kit.ArkUI';

interface InteractionRequest {
    id: number;
    kind: string;
    value: string;
    details: string;
}

export class WindInteraction {
    private disposed: boolean = false;

    constructor(
        private readonly ui: UIContext,
        private readonly complete: (id: number, value: string, error: string) => void,
    ) {}

    dispose(): void {
        this.disposed = true;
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
        const context = this.ui.getHostContext() as common.UIAbilityContext;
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
