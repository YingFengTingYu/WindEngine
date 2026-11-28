import { window } from '@kit.ArkUI';
import { util } from '@kit.ArkTS';
import { i18n } from '@kit.LocalizationKit';
import { WindMouseCursor } from './WindMouseCursor';
import { WindInteraction } from './WindInteraction';

// Use the export object provided by XComponent.onLoad for this particular surface.
export interface WindNativeSession {
    configure(
        storage: string,
        resourceDirectory: string,
        windowId: number,
        width: number,
        height: number,
        commands: (name: string, payload: string) => void,
        cacheRoot: string,
        systemLanguage?: () => string,
    ): void;
    speechVoices(json: string): void;
    speechCompleted(owner: number, request: string, success: number): void;
    interactionCompleted(id: number, value: string, error: string): void;
    setActive(active: number): void;
    key(code: number, pressed: number): void;
    wheel(delta: number): void;
    dispose(): void;
}
export interface WindSpeechAdapter {
    attach(): void;
    detach(): void;
    setForeground(active: boolean): void;
    dispatch(owner: number, command: number, request: string, text: string, language: string, voiceId: string, volume: number, rate: number): void;
}
interface SpeechPayload {
    owner: number;
    command: number;
    request: string;
    text: string;
    language: string;
    voiceId: string;
    volume: number;
    rate: number;
}
interface CursorPayload {
    png: string;
    width: number;
    height: number;
    x: number;
    y: number;
    type: number;
}
interface BooleanPayload {
    enabled: boolean;
}
interface ErrorPayload {
    message: string;
}

export class WindSession {
    private readonly cursor: WindMouseCursor = new WindMouseCursor();
    private disposed: boolean = false;
    private readonly interaction: WindInteraction;
    constructor(
        private readonly native: WindNativeSession,
        private readonly mainWindow: window.Window,
        storage: string,
        resourceDirectory: string,
        logicalWidth: number,
        logicalHeight: number,
        private readonly textInput: (enabled: boolean) => void,
        private readonly exited: () => void,
        private readonly error: (message: string) => void,
        cacheRoot: string = storage,
        private readonly speech?: WindSpeechAdapter,
    ) {
        const windowId = mainWindow.getWindowProperties().id;
        this.cursor.attachWindow(windowId);
        this.interaction = new WindInteraction(mainWindow.getUIContext(), (id: number, value: string, error: string): void => {
            native.interactionCompleted(id, value, error);
        });
        native.configure(storage, resourceDirectory, windowId, logicalWidth, logicalHeight, (name: string, payload: string) => {
            this.command(name, payload);
        }, cacheRoot, (): string => i18n.System.getSystemLanguage());
        if (this.speech) this.speech.attach();
        else native.speechVoices('[]');
        this.speech?.setForeground(true);
    }
    setActive(active: boolean): void {
        if (this.disposed) return;
        this.speech?.setForeground(active);
        this.native.setActive(active ? 1 : 0);
    }
    key(code: number, pressed: boolean): void {
        if (!this.disposed) this.native.key(code, pressed ? 1 : 0);
    }
    wheel(delta: number): void {
        if (!this.disposed) this.native.wheel(delta);
    }
    refreshCursor(): void {
        if (!this.disposed) this.cursor.refresh();
    }
    dispose(): void {
        if (this.disposed) return;
        this.disposed = true;
        this.speech?.detach();
        this.interaction.dispose();
        this.native.dispose();
        this.cursor.detachWindow();
    }
    private command(name: string, payload: string): void {
        if (this.disposed) return;
        if (name === 'interaction') {
            this.interaction.begin(payload);
        } else if (name === 'speech') {
            const command = JSON.parse(payload) as SpeechPayload;
            this.speech?.dispatch(command.owner, command.command, command.request, command.text, command.language, command.voiceId, command.volume, command.rate);
        } else if (name === 'cursor') {
            const request = JSON.parse(payload) as CursorPayload;
            const bytes = request.png.length > 0 ? new util.Base64Helper().decodeSync(request.png) : new Uint8Array(0);
            this.cursor.setCursor(
                bytes.buffer as ArrayBuffer,
                request.width,
                request.height,
                request.x,
                request.y,
                request.type,
            );
        } else if (name === 'fullScreen') {
            const state = JSON.parse(payload) as BooleanPayload;
            this.mainWindow.setWindowLayoutFullScreen(state.enabled).catch((exception: Error) => {
                this.error(exception.message);
            });
        } else if (name === 'textInput') {
            this.textInput((JSON.parse(payload) as BooleanPayload).enabled);
        } else if (name === 'exit') {
            this.exited();
        } else if (name === 'error') {
            this.error((JSON.parse(payload) as ErrorPayload).message);
        }
    }
}
