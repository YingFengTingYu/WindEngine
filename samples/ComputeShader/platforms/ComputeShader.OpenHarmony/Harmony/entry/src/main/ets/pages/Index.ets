import { common } from '@kit.AbilityKit';
import { window } from '@kit.ArkUI';
import { WindSession, WindNativeSession } from '../wind/WindSession';

@Entry
@Component
struct Index {
    private session: WindSession | undefined = undefined;
    private alive: boolean = true;
    private readonly activeChanged = (active: boolean): void => {
        this.session?.setActive(active);
    };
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
                    (_enabled: boolean): void => {},
                    (): void => {
                        this.context().terminateSelf();
                    },
                    (message: string): void => {
                        console.error('WindEngine: ' + message);
                    },
                    this.context().cacheDir,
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
            .onLoad((exports: Object): void => {
                this.connect(exports as WindNativeSession);
            })
            .onHover((): void => {
                this.session?.refreshCursor();
            });
    }
}
