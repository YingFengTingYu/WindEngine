import { UIAbility } from '@kit.AbilityKit';
import { window } from '@kit.ArkUI';

export default class EntryAbility extends UIAbility {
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
