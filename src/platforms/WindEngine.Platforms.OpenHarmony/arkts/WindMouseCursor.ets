import { image } from '@kit.ImageKit';
import { pointer } from '@kit.InputKit';
import { hilog } from '@kit.PerformanceAnalysisKit';
import { deviceInfo } from '@kit.BasicServicesKit';

interface CursorRequest {
    png: ArrayBuffer;
    width: number;
    height: number;
    focusX: number;
    focusY: number;
    type: number;
}

interface CachedCursor {
    png: Uint8Array;
    width: number;
    height: number;
    pixelMap: image.PixelMap;
}

export class WindMouseCursor {
    private windowId: number = -1;
    private current: CursorRequest | undefined = undefined;
    private pending: CursorRequest | undefined = undefined;
    private applying: boolean = false;
    private cache: Map<number, CachedCursor> = new Map();

    attachWindow(windowId: number): void {
        this.windowId = windowId;
    }

    detachWindow(): void {
        this.windowId = -1;
        this.current = undefined;
        this.pending = undefined;
        if (!this.applying) {
            this.releaseCache();
        }
    }

    setCursor(png: ArrayBuffer, width: number, height: number, focusX: number, focusY: number, type: number): void {
        if (this.windowId < 0) {
            return;
        }

        this.current = { png, width, height, focusX, focusY, type };
        this.schedule(this.current);
    }

    refresh(): void {
        if (this.windowId < 0 || this.current === undefined || this.applying) {
            return;
        }

        try {
            // ArkUI 在窗口布局、悬停区域变化时可能恢复系统光标。
            // The public name for the custom cursor style was added in API 22.
            const customCursorStyle: number = -100;
            const expectedStyle: number =
                this.current.png.byteLength === 0
                    ? this.getSystemStyle(this.current.type)
                    : customCursorStyle;
            if (pointer.getPointerStyleSync(this.windowId) !== expectedStyle) {
                this.schedule(this.current);
            }
        } catch (err) {
            hilog.error(0, 'WindEngine', 'Failed to query mouse cursor: %{public}s', JSON.stringify(err));
        }
    }

    private schedule(cursor: CursorRequest): void {
        this.pending = cursor;
        if (!this.applying) {
            this.applyPending();
        }
    }

    private async applyPending(): Promise<void> {
        this.applying = true;
        try {
            // 串行应用并合并等待中的变化，避免旧异步请求覆盖新的悬停状态。
            while (this.windowId >= 0 && this.pending !== undefined) {
                const cursor = this.pending;
                this.pending = undefined;
                try {
                    if (cursor.png.byteLength === 0) {
                        await pointer.setPointerStyle(this.windowId, this.getSystemStyle(cursor.type));
                        continue;
                    }
                    const pixelMap = this.getPixelMap(cursor);
                    if (deviceInfo.sdkApiVersion >= 15) {
                        await pointer.setCustomCursor(
                            this.windowId,
                            {
                                pixelMap: pixelMap,
                                focusX: cursor.focusX,
                                focusY: cursor.focusY,
                            },
                            { followSystem: false },
                        );
                    } else {
                        // API 13/14 使用旧重载，系统不提供关闭光标二次缩放的配置。
                        await pointer.setCustomCursor(this.windowId, pixelMap, cursor.focusX, cursor.focusY);
                    }
                } catch (err) {
                    hilog.error(0, 'WindEngine', 'Failed to set game mouse cursor: %{public}s', JSON.stringify(err));
                }
            }
        } finally {
            this.applying = false;
            if (this.windowId < 0) {
                this.releaseCache();
            }
        }
    }

    private getSystemStyle(type: number): pointer.PointerStyle {
        switch (type) {
            case 1:
                return pointer.PointerStyle.HAND_POINTING;
            case 2:
                return pointer.PointerStyle.TEXT_CURSOR;
            default:
                return pointer.PointerStyle.DEFAULT;
        }
    }

    private getPixelMap(cursor: CursorRequest): image.PixelMap {
        const bytes = new Uint8Array(cursor.png);
        const cached = this.cache.get(cursor.type);
        if (
            cached !== undefined &&
            cached.width === cursor.width &&
            cached.height === cursor.height &&
            cached.png.length === bytes.length &&
            cached.png.every((value: number, index: number): boolean => value === bytes[index])
        ) {
            return cached.pixelMap;
        }

        const source = image.createImageSource(cursor.png);
        let pixelMap: image.PixelMap;
        try {
            pixelMap = source.createPixelMapSync({
                desiredSize: { width: cursor.width, height: cursor.height },
                desiredPixelFormat: image.PixelMapFormat.RGBA_8888,
            });
        } finally {
            source.release().catch((err: Error) => {
                hilog.error(0, 'WindEngine', 'Failed to release cursor image source: %{public}s', JSON.stringify(err));
            });
        }

        if (cached !== undefined) {
            this.releasePixelMap(cached.pixelMap);
        }
        this.cache.set(cursor.type, { png: bytes, width: cursor.width, height: cursor.height, pixelMap: pixelMap });
        return pixelMap;
    }

    private releaseCache(): void {
        this.cache.forEach((cursor: CachedCursor) => this.releasePixelMap(cursor.pixelMap));
        this.cache.clear();
    }

    private releasePixelMap(pixelMap: image.PixelMap): void {
        pixelMap.release().catch((err: Error) => {
            hilog.error(0, 'WindEngine', 'Failed to release cursor pixel map: %{public}s', JSON.stringify(err));
        });
    }
}
