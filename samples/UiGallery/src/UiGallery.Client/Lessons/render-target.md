## 画完一张图，再把它贴出来

用 `Render.CreateSceneRenderTarget(width, height)` 创建 GPU 目标，然后用 `Render.CreateGraphics(target)` 画到它上面。画完调用 `PrepareForReuse()` 归还临时的 Graphics。用常规 `DrawImage` 或 `UiImageNode` 显示目标。一个目标还在当前命令中作为输出时，别同时将它当作输入纹理。

预览把同一个三角形画进两张 160 × 120 的目标。右侧请求 4× MSAA，实际样本数会显示在下面。设备回退至 1× 时两边都会有明显的锯齿。

<!-- preview -->
<!-- code -->

要做模糊、描边或调色，先把场景画进目标，再把纹理传给后续的 RenderEffect。用同版本的 `WindEngine.Shaders.Build` 构建 Slang / WindFX 源文件，或让清单引用已经生成的 `.windfx`。先查 `Render.SupportsRenderEffects`，确认提供了当前后端的 shader 变体。

窗口尺寸变化时，只在目标像素尺寸真的变化后重建纹理。退出这一页时一起释放临时目标。

## 给已经画好的图加滤镜

加载打包的 `RenderEffectDefinition` 后，用 `Render.RenderDevice.GetEffect(lease.Value)` 取得效果。用 `SetCurrentTechnique` 选择 WindFX 声明的 technique。参数名要和源文件相同。下面假定效果里有 `Default` 和 `Tint`。

```csharp
if (!Render.SupportsRenderEffects)
{
    graphics.DrawImage(sceneTarget, x, y);
    return;
}

effect.SetCurrentTechnique("Default");
effect.SetColor("Tint", new Color(128, 215, 245));
using var passes = new RenderEffectAutoState(graphics, effect);
while (!passes.IsDone)
{
    graphics.DrawImage(sceneTarget, x, y);
    passes.NextPass();
}
```

把效果资源的租约留到效果用完。要做两轮模糊时，先把 X 方向输出写到第二张纹理，再从第二张纹理采样并画 Y 方向。用两张目标交替做输入和输出。

[场景 MSAA](../../../../../docs/wiki/图形后端.md#场景-msaa) · [WindFX 构建](../../../../../docs/资源构建.md#效果与基础着色器)
