import { Want } from '@kit.AbilityKit';
import { window } from '@kit.ArkUI';
import { util } from '@kit.ArkTS';
import { i18n } from '@kit.LocalizationKit';
import { WindMouseCursor } from './WindMouseCursor';
import { WindInteraction } from './WindInteraction';
import { WindGravity } from './WindGravity';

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
    notificationActivated(payload: string): void;
    interactionCompleted(id: number, value: string, error: string): void;
    layoutFullScreenChanged?(enabled: number): void;
    setActive(active: number): void;
    updateGravity?(x: number, y: number, z: number, timestamp: number, turns: number, fused: number): void;
    setSafeAreaInsets(width: number, height: number, left: number, top: number, right: number, bottom: number): void;
    setTextInputWindow?(left: number, top: number, keyboardHeight: number): void;
    key(code: number, pressed: number): void;
    wheel(delta: number, horizontal: number): void;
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

let notificationSession: WindNativeSession | undefined;
const pendingNotifications: string[] = [];

export function captureWindNotification(want: Want): void {
    const payload = want.parameters?.['windNotification'];
    if (typeof payload !== 'string') return;
    if (notificationSession) notificationSession.notificationActivated(payload);
    else {
        if (pendingNotifications.length === 32) pendingNotifications.shift();
        pendingNotifications.push(payload);
    }
}

export class WindSession {
    private readonly cursor: WindMouseCursor = new WindMouseCursor();
    private fullScreenChange: Promise<void> = Promise.resolve();
    private disposed: boolean = false;
    private readonly interaction: WindInteraction;
    private readonly native: WindNativeSession;
    private readonly mainWindow: window.Window;
    private readonly textInput: (enabled: boolean) => void;
    private readonly exited: () => void;
    private readonly error: (message: string) => void;
    private readonly speech?: WindSpeechAdapter;
    private readonly gravity?: WindGravity;
    constructor(
        native: WindNativeSession,
        mainWindow: window.Window,
        storage: string,
        resourceDirectory: string,
        logicalWidth: number,
        logicalHeight: number,
        textInput: (enabled: boolean) => void,
        exited: () => void,
        error: (message: string) => void,
        cacheRoot: string = storage,
        speech?: WindSpeechAdapter,
        enableGravity: boolean = false,
    ) {
        this.native = native;
        this.mainWindow = mainWindow;
        this.textInput = textInput;
        this.exited = exited;
        this.error = error;
        this.speech = speech;
        if (enableGravity && native.updateGravity) {
            this.gravity = new WindGravity((x: number, y: number, z: number, timestamp: number, turns: number, fused: number): void => {
                this.native.updateGravity?.(x, y, z, timestamp, turns, fused);
            });
        }
        const windowId = mainWindow.getWindowProperties().id;
        this.cursor.attachWindow(windowId);
        this.interaction = new WindInteraction(mainWindow.getUIContext(), (id: number, value: string, error: string): void => {
            native.interactionCompleted(id, value, error);
        });
        native.configure(storage, resourceDirectory, windowId, logicalWidth, logicalHeight, (name: string, payload: string) => {
            this.command(name, payload);
        }, cacheRoot, (): string => i18n.System.getSystemLanguage());
        notificationSession = native;
        for (const payload of pendingNotifications.splice(0)) native.notificationActivated(payload);
        this.publishFullScreen();
        if (this.speech) this.speech.attach();
        else native.speechVoices('[]');
        this.speech?.setForeground(true);
        this.gravity?.setActive(true);
        for (const type of this.safeAreaTypes) {
            this.safeAreas.set(type, mainWindow.getWindowAvoidArea(type));
        }
        if (native.setTextInputWindow) {
            this.keyboardArea = mainWindow.getWindowAvoidArea(window.AvoidAreaType.TYPE_KEYBOARD).bottomRect;
            try {
                mainWindow.on('windowRectChange', this.windowRectChanged);
                this.observingWindowRect = true;
            } catch {
                // Some devices only support size changes on this window.
            }
        }
        mainWindow.on('avoidAreaChange', this.avoidAreaChanged);
        mainWindow.on('windowSizeChange', this.windowSizeChanged);
        this.publishSafeArea();
        this.publishTextInputWindow();
    }
    private readonly safeAreaTypes: window.AvoidAreaType[] = [
        window.AvoidAreaType.TYPE_SYSTEM, window.AvoidAreaType.TYPE_CUTOUT, window.AvoidAreaType.TYPE_NAVIGATION_INDICATOR,
    ];
    private readonly safeAreas: Map<window.AvoidAreaType, window.AvoidArea> = new Map();
    private keyboardArea?: window.Rect;
    private observingWindowRect: boolean = false;
    private readonly avoidAreaChanged = (data: window.AvoidAreaOptions): void => {
        if (data.type === window.AvoidAreaType.TYPE_KEYBOARD) {
            this.keyboardArea = data.area.bottomRect;
            this.publishTextInputWindow();
            return;
        }
        if (!this.safeAreaTypes.includes(data.type)) return;
        this.safeAreas.set(data.type, data.area);
        this.publishSafeArea();
    };
    private readonly windowSizeChanged = (_size: window.Size): void => {
        this.publishSafeArea();
        this.publishFullScreen();
        this.publishTextInputWindow();
    };
    private readonly windowRectChanged = (_change: window.RectChangeOptions): void => {
        this.publishTextInputWindow();
    };

    private publishTextInputWindow(): void {
        if (this.disposed || !this.native.setTextInputWindow) return;
        const properties = this.mainWindow.getWindowProperties();
        const drawable = properties.drawableRect;
        const keyboard = this.keyboardArea;
        const height = keyboard && keyboard.height > 0
            ? Math.max(0, drawable.top + drawable.height - Math.max(drawable.top, keyboard.top)) : 0;
        this.native.setTextInputWindow(properties.windowRect.left + drawable.left, properties.windowRect.top + drawable.top, height);
    }

    private publishFullScreen(): void {
        if (!this.disposed) this.native.layoutFullScreenChanged?.(this.mainWindow.getWindowProperties().isLayoutFullScreen ? 1 : 0);
    }

    private publishSafeArea(): void {
        if (this.disposed) return;
        const bounds = this.mainWindow.getWindowProperties().windowRect;
        let left = 0, top = 0, right = 0, bottom = 0;
        for (const area of this.safeAreas.values()) {
            left = Math.max(left, area.leftRect.width);
            top = Math.max(top, area.topRect.height);
            right = Math.max(right, area.rightRect.width);
            bottom = Math.max(bottom, area.bottomRect.height);
        }
        this.native.setSafeAreaInsets(bounds.width, bounds.height, left, top, right, bottom);
    }

    setActive(active: boolean): void {
        if (this.disposed) return;
        this.speech?.setForeground(active);
        this.gravity?.setActive(active);
        this.native.setActive(active ? 1 : 0);
        if (active) this.publishTextInputWindow();
    }
    key(code: number, pressed: boolean): void {
        if (!this.disposed) this.native.key(code, pressed ? 1 : 0);
    }
    wheel(delta: number, horizontal: number = 0): void {
        if (!this.disposed) this.native.wheel(delta, horizontal);
    }
    refreshCursor(): void {
        if (!this.disposed) this.cursor.refresh();
    }
    dispose(): void {
        if (this.disposed) return;
        this.disposed = true;
        if (notificationSession === this.native) notificationSession = undefined;
        this.mainWindow.off('avoidAreaChange', this.avoidAreaChanged);
        this.mainWindow.off('windowSizeChange', this.windowSizeChanged);
        if (this.observingWindowRect) this.mainWindow.off('windowRectChange', this.windowRectChanged);
        this.speech?.detach();
        this.gravity?.setActive(false);
        this.interaction.dispose();
        this.native.dispose();
        this.cursor.detachWindow();
    }
    private command(name: string, payload: string): void {
        // A final replacement can be queued by native.dispose() after the view closes.
        if (this.disposed) {
            if (name === 'interaction') this.interaction.finishNotifications(payload);
            return;
        }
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
            this.fullScreenChange = this.fullScreenChange.then(async (): Promise<void> => {
                if (this.disposed) return;
                await this.mainWindow.setWindowLayoutFullScreen(state.enabled);
                this.publishFullScreen();
            }).catch((exception: Error) => {
                if (!this.disposed) this.error(exception.message);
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
