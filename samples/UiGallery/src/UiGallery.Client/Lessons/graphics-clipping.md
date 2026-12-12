## 裁剪只影响后续命令

`SetClipRect` 用新区域替换当前裁剪框，并限制在目标范围。`ClipRect` 用传入区域和当前区域求交。两者都支持 `Rect`、`FRect` 或四个数值。`ClearClipRect` 恢复目标的默认裁剪范围。

在 `ClipRect` 预览中，先画出绿色和橙色边框，贴图只出现在交集里。改变第二个框的位置就能看到裁剪结果随之移动。框的坐标叠加当前 `Translate`，通常在设定裁剪前先确定坐标系。

<!-- graphics: SetClipRect, ClipRect -->

做滚动视口时，把临时裁剪放在成对的 `PushState` / `PopState` 中。`ClearClipRect` 会恢复整个目标的范围，嵌套视口则需要回到上一级留下的裁剪。

<!-- graphics: ClearClipRect -->

[清除区域](graphics-shapes) · [DrawingContext API 索引](graphics-api)
