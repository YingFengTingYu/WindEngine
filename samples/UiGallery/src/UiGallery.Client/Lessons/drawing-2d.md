## 在场景上加一张能旋转的贴图

拖动预览中的滑块，从 0° 转到 90°。十字线不动，信标绕交点转动。它的中心始终落在同一个点上，背景和贴图使用了不同的绘制命令。

<!-- preview -->

## 把预览接到 FirstGame

先按[资源课](resources) 给 Beacon 加入 PNG，保留 `OnDraw` 中的 `bounds` 和 `var sprite = beaconLease!.Value;`。用下面这段替换最后一行 `graphics.DrawImage(...)`。`Transform2D` 在 `WindEngine`，`DrawingContext` 在 `WindEngine.Graphics.Drawing`。

<!-- code -->

1. `Transform2D.Identity` 从没有偏移、旋转和缩放的状态开始。`Scale(.53f, .53f)` 等比缩小贴图。
2. `RotateDeg(30f)` 按角度旋转。如果用时间控制，可在 `OnUpdate` 累加弧度，改用 `RotateRad`。两种单位不要混用。
3. `DrawImageTransform` 的末两个参数决定中心点。改成 `bounds.X + (float)(bounds.Width * position)` 就能让图片跟随方块左右移动。要与方块一样平滑，使用它绘制时的插值位置。

## 看不见图时按绘制顺序检查

主场景先画背景、地面、角色，最后画提示文字，随后引擎绘制 UI。若先画贴图再整屏填充，背景会把它盖住。可以先用 `SetColor` 和 `FillRect` 在中心画一个 4 × 4 的亮点，判断是位置算错还是图片没有出现。

坐标 X 向右，Y 向下。可见区域左上角从 `Viewport.LogicalBounds` 读取。`DrawString` 的 Y 是基线。希望控件自动贴齐边缘时，可以直接用 [UiLabelNode](text)。

## 后面几课的代码怎样复制

每张 2D 预览都画进 480 × 230 的独立目标。示例中的 `g` 是这次绘制的画布，`frame` 是 [Gallery 提供的预览参数](../GraphicsLab.cs)。将 `frame.Amount` 换成 0 到 1 的数，`MidX` 和 `MidY` 换成画面中心，`frame.Sprite` 换成上面的 `sprite`。`frame.Centered(w, h)` 生成以画面中心为中心的矩形。

[图元与清除](graphics-shapes) · [贴图和图集](graphics-images) · [坐标变换](graphics-transforms) · [离屏渲染](render-target)
