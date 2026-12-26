## 裁剪只影响后续命令

`SetClipRect` 用新区域替换当前裁剪框，并限制在目标范围。`ClipRect` 用传入区域和当前区域求交。两者都支持 `Rect`、`FRect` 或四个数值。`ClearClipRect` 恢复目标的默认裁剪范围。

在 `ClipRect` 预览中，先画出绿色和橙色边框，贴图只出现在交集里。改变第二个框的位置就能看到裁剪结果随之移动。框的坐标叠加当前 `Translate`，通常在设定裁剪前先确定坐标系。

<!-- graphics: SetClipRect, ClipRect -->

## 算一次交集

假定外层从 x = 20 开始，宽 100，内层从 x = 80 开始，宽 90。两者重叠的区间是 80 到 120，只有 40 个单位。内层再向右移 40，就没有任何可画的宽度了。看到内容突然消失，可以直接检查 `g.ClippingRectangle` 的宽高。

做滚动视口时，把临时裁剪放在成对的 `PushState` / `PopState` 中。`ClearClipRect` 会恢复整个目标的范围，嵌套视口则需要回到上一级留下的裁剪。

```csharp
g.PushState();
try
{
    g.ClipRect(20, 20, 160, 80);
    g.Translate(20, 20 - scrollY);
    g.DrawImage(sprite, 0, 0);
}
finally { g.PopState(); }
```

这里先定视口，再把内容上移 `scrollY`。如果先平移后裁剪，窗口也会跟着滚走。选中 `ClearClipRect`，拖动滑块越过中点，比较清掉裁剪前后的纹理范围。

<!-- graphics: ClearClipRect -->

## 沿曲线移动聚光灯

选中 `PushMask`。金色点按路径长度等距排列。拖动滑块，圆形亮区沿三次 Bézier 曲线前进。外层圆角矩形限定整张卡片，内层反向圆形遮罩只允许在圆外画半透明深色。退出内层作用域后，路径标记又能画进亮区。

<!-- graphics: PushMask -->

`Path2D` 位于 `WindEngine.Animation`，`Mask` 位于 `WindEngine.Graphics.Drawing`。实际游戏中可缓存路径和遮罩，只在每帧传入新的偏移。把 `Mask.Path(path)` 用作遮罩时，路径会自动连回起点，形成封闭区域。

[清除区域](graphics-shapes) · [DrawingContext API 索引](graphics-api)
