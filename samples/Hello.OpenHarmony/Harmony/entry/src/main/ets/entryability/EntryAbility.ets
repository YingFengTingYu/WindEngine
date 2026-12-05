import { captureWindNotification } from '../wind/WindSession';
import { UIAbility, Want } from '@kit.AbilityKit';
import { window } from '@kit.ArkUI';

export default class EntryAbility extends UIAbility {
    onCreate(want: Want): void {
        captureWindNotification(want);
    }
    onNewWant(want: Want): void {
        captureWindNotification(want);
    }
    onWindowStageCreate(stage: window.WindowStage): void {
        stage.loadContent('pages/Index');
    }
    onForeground(): void {
        this.context.eventHub.emit('windActive', true);
    }
    onBackground(): void {
        this.context.eventHub.emit('windActive', false);
    }
}
