## 先把方形窗口拉宽

蓝色是 320 × 180 的设计区域。绿色细框向内缩了 5 个单位，便于判断边缘是否被切掉。先选 Fit，把宽高比调到 1.00，再调到 2.40。两次都能看清整个圆和边框，黑边会从上下换到左右。

<!-- preview -->

## 用同一个设计尺寸试四种策略

- `Fit` 保留整个画面，未使用的窗口区域留黑。适合不能裁掉棋盘边缘的场景。
- `Expand` 保持比例，允许看见更多世界。深绿色是多出来的区域。背景绘制要从 `LogicalBounds` 的左上角开始，它可能是负数。
- `Cover` 填满窗口，部分边框消失。把必须可见的 HUD 放在安全区。
- `Stretch` 独立缩放两轴。圆被拉成椭圆时，可以直接看到失真的方向。

## 把设计坐标投到屏幕上

预览把滑块决定的小窗口交给真实的 `Viewport.Create`。用下面这段代码比较逻辑坐标和像素坐标。指针位于留黑区域时，`TryPixelsToLogical` 返回 false。

```csharp
using WindEngine.Display;

var view = Viewport.Create(640, 480, 320, 180, new(ScreenScaleMode.Fit));
var center = view.Transform.LogicalToPixels(160, 90);
bool inside = view.TryPixelsToLogical(320, 8, out var logical);
```

中心应落在 (320, 240)。设计区域高 360 像素，上下各留 60 像素，因此 (320, 8) 在上方黑边里。

[在游戏类里选择策略](game-loop) · [检查真实窗口](system-services) · [输入坐标](input)
