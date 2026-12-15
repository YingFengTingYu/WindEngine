## 画完一张图，再把它贴出来

小地图、物品预览和后处理都会先把画面画进一张纹理。`Render.CreateSceneRenderTarget(width, height)` 创建 GPU 目标，`Render.BorrowGraphics(target)` 暂时把绘制指向它。退出 `using` 后恢复原来的绑定，再用 `DrawImage` 或 `UiImageNode` 显示结果。

目标和画布有不同的使用期限。场景进入时创建目标并存到字段。每次更新画面时短暂借用画布。离开场景后先解除节点的图片引用，再释放目标。这样下一帧还可以继续用同一张纹理。

预览把同一个三角形画进两张 160 × 120 的目标。右侧请求 4× MSAA，实际样本数会显示在下面。设备回退至 1× 时两边都会有明显的锯齿。

<!-- preview -->
<!-- code -->

左边和右边的三角形使用相同顶点。右侧如果也是 1×，说明设备回退了，看 `ActualSampleCount` 可以确认。放大预览改变的是 UI 尺寸，目标仍是 160 × 120。想提高真实细节时要增加目标本身的分辨率。

如果需要跨帧持有独立画布，才使用 `Render.CreateGraphics(target)`，用完调用 `PrepareForReuse()` 归还。不要把这一步用在 `OnDraw` 参数或借用的画布上。

要做模糊、描边或调色，先把场景画进目标，再把纹理传给后续的 RenderEffect。用同版本的 `WindEngine.Shaders.Build` 构建 Slang / WindFX 源文件，或让清单引用已经生成的 `.windfx`。先查 `Render.SupportsRenderEffects`，确认提供了当前后端的 shader 变体。

窗口尺寸变化时，只在目标像素尺寸真的变化后重建纹理。退出这一页时一起释放临时目标。

## 给已经画好的图加滤镜

加载打包的 `RenderEffectDefinition` 后，可以通过当前画布的 `graphics.GetEffect(lease.Value)` 取得效果。用 `SetCurrentTechnique` 选择 WindFX 声明的 technique。参数名要和源文件相同。下面假定效果里有 `Default` 和 `Tint`。

```csharp
if (!Render.SupportsRenderEffects)
{
    graphics.DrawImage(sceneTarget, x, y);
    return;
}

var effect = graphics.GetEffect(lease.Value);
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
