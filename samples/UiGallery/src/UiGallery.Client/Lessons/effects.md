## 跟踪一次绘制的两个输出

实验使用仓库的 [TwoTargets](../../../../../tests/RenderEffectBlend/TwoTargets.windfx.json)。把滑块从左拖到右，两个画面里的图案会同步移动。左边来自普通精灵，右边来自单独绑定的 `DetailTexture`。它们使用相同的顶点位置和 UV。

<!-- preview -->

## 读片元着色器的返回值

`VSMain` 给出位置、纹理坐标和顶点色。`PSMain` 返回一个结构体，`SV_Target0` 和 `SV_Target1` 决定颜色写入哪个附件。应用层只提交一次精灵绘制。

<!-- code: TwoTargets.slang -->

## 在应用里借用多目标画布

准备两张等大的普通渲染目标。定义从编译好的 WindFX 载入，应用先检查 `Render.SupportsRenderEffects`、`Render.GraphicsDriver.MaxColorTargets` 和 `effect.IsSupported`。完整运行逻辑见 [EffectPreview](../GalleryDemos.Rendering.cs)。

```csharp
using var scope = Render.BorrowGraphics(first, second);
var g = scope.Graphics;
var effect = g.GetEffect(definition);
effect.SetTexture("DetailTexture", detail);
using var passes = new RenderEffectAutoState(g, effect);
while (!passes.IsDone)
{
    g.DrawImage(sprite, 20, 10);
    passes.NextPass();
}
```

采样用的图片要独立于当前输出。先结束效果与画布作用域，再把两张目标交给 UI 采样。设备仅支持单目标时，可以分两次绘制。

[单目标与 MSAA](render-target) · [计算着色器](compute) · [WindFX 构建](../../../../../docs/资源构建.md#效果与基础着色器)
