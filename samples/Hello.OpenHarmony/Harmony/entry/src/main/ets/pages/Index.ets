import { HarmonySpeech } from '../wind/HarmonySpeech';
import { common } from '@kit.AbilityKit';
import { deviceInfo } from '@kit.BasicServicesKit';
import { window } from '@kit.ArkUI';
import { WindSession, WindNativeSession } from '../wind/WindSession';

class WheelModifier implements AttributeModifier<XComponentAttribute> {
    constructor(private readonly changed: (event: AxisEvent) => void) {}
    applyNormalAttribute(attribute: XComponentAttribute): void {
        if (deviceInfo.sdkApiVersion >= 17) attribute.onAxisEvent(this.changed);
    }
}

@Entry
@Component
struct Index {
    private session: WindSession | undefined = undefined;
    private imeEnabled: boolean = false;
    private alive: boolean = true;
    private readonly activeChanged = (active: boolean): void => {
        this.session?.setActive(active);
    };
    private readonly wheel: WheelModifier = new WheelModifier((event: AxisEvent): void => {
        this.session?.wheel(-event.verticalAxis * 8, event.horizontalAxis * 8);
    });
    private context(): common.UIAbilityContext {
        return this.getUIContext().getHostContext() as common.UIAbilityContext;
    }
    aboutToAppear(): void {
        this.alive = true;
        this.context().eventHub.on('windActive', this.activeChanged);
    }
    aboutToDisappear(): void {
        this.alive = false;
        this.context().eventHub.off('windActive', this.activeChanged);
        this.session?.dispose();
        this.session = undefined;
    }
    onPageShow(): void {
        this.session?.setActive(true);
    }
    onPageHide(): void {
        this.session?.setActive(false);
    }
    onBackPress(): boolean {
        if (this.imeEnabled) return false;
        this.session?.key(2, true);
        this.session?.key(2, false);
        return true;
    }
    private connect(exports: WindNativeSession): void {
        window
            .getLastWindow(this.context())
            .then((mainWindow: window.Window): void => {
                if (!this.alive) {
                    exports.dispose();
                    return;
                }
                this.session = new WindSession(
                    exports,
                    mainWindow,
                    this.context().filesDir,
                    this.context().resourceDir,
                    1280,
                    720,
                    (enabled: boolean): void => {
                        this.imeEnabled = enabled;
                    },
                    (): void => {
                        this.context().terminateSelf();
                    },
                    (message: string): void => {
                        console.error('WindEngine: ' + message);
                    },
                    this.context().cacheDir,
                    new HarmonySpeech(exports),
                );
            })
            .catch((error: Error): void => {
                exports.dispose();
                console.error(error.message);
            });
    }
    build() {
        XComponent({ id: 'WindSurface', type: XComponentType.SURFACE, libraryname: 'entry' })
            .width('100%')
            .height('100%')
            .focusable(true)
            .defaultFocus(true)
            .attributeModifier(this.wheel)
            .onLoad((exports: Object): void => {
                this.connect(exports as WindNativeSession);
            })
            .onHover((): void => {
                this.session?.refreshCursor();
            });
    }
}
