## 数一数被放大的纹素

实验从 72 × 72 的图案中截取 10 × 10 像素。把放大倍数调到 16，切换两种采样。最近邻在边界处保留成块的颜色，线性采样会混合邻近纹素。观察斜边最容易看出差别。

<!-- preview -->

```csharp
var transform = Transform2D.Identity;
transform.Scale(16, 16);
graphics.DrawImageTransformHelper(texture, ref transform,
    new Rect(23, 22, 10, 10), 160, 110, true);
```

最后一个参数决定是否使用线性采样。把它改为 false，再比较同一区域。

## 区分三个尺寸

- `Width` 和 `Height` 用于逻辑绘制与源矩形。
- `PixelWidth` 和 `PixelHeight` 表示图片本身的实际像素尺寸。
- 底层纹理可能是一整页图集。用 [CaptureResidency](resource-delivery) 能看到实际占用的纹理宽高。

像素画希望边界清晰时先试最近邻。缩放 UI 时试线性采样，图集还要留边，避免采到相邻图案。

## 上传前选好编码

`AssetTextureInfo` 描述编码、色彩空间、透明度与 mip 层。`TextureUploadPlanner` 根据设备能力选择上传路径，`TextureConverter` 处理转换和缓存。Basis 资源可以转码到合适的格式，大图可以使用 `TiledImage` 分页。

用同一张素材在目标设备比较包体、首帧加载时间和实际驻留尺寸。检查半透明描边时，确认构建和绘制使用的 Alpha 约定一致。

[纹理上传路径](../../../../../docs/wiki/核心包.md#textures) · [图集和资源构建](../../../../../docs/资源构建.md) · [绘制状态](graphics-state)
