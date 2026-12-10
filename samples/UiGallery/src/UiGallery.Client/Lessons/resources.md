## 一张 PNG 怎么进游戏

1. 在解决方案根目录的 `assets` 放 `main.pack.json` 和 PNG。把清单的 `package` 改成游戏自己的名字，给图片一个稳定的 ID。
2. 在 `src/Beacon.Client/Beacon.Client.csproj` 引用同版本的 `WindEngine.Build`，再加 `<WindResource Include="../../assets/main.pack.json" LogicalName="beacon.catalog" />`。构建之后，`wind-assets/` 里会出现目录和按哈希命名的 bundle。
3. 在 App 中调用 `Resources.MountAssetCatalog("beacon", "beacon.catalog")`。用生成的资源类拿到 `ResourceRef<Image>`，调用 `Load()`，把 `lease.Value` 交给节点。在释放租约前先从节点移除图片。

下面是 Gallery 的基础图文清单。

<!-- code -->

预览中的图从 `ui.gallery:Beacon` 加载。点「释放租约」后预览会清空。重新加载用的还是同一个资源 ID。

<!-- preview -->

## 什么时候拆包

把启动界面的图文放在首包。音频、视频和地图可以按使用时机拆开。用不同 `package` 和 catalog 隔离版本独立的素材。也可以在一个清单里用 `bundles.rules` 匹配组名，例如让 `audio` 和 `video` 分别落到不同 bundle。

Gallery 用基础图文、媒体、模型和可选 Spine 四份清单，媒体目录又分音频与视频两个 bundle。跨目录引用时在清单声明 `imports`，并在使用前挂载被引用的包。下载交付用 `AssetDelivery` 预取场景和依赖，再挂载该快照。

原型可以先用 PNG。大量小图共用一个图集，大地图分块。根据目标设备选择压缩格式，用同样的发布设备看透明边缘和加载时间。

## 换图时先保留新租约

`Resources.Get<Image>(id)` 和生成的资源属性都返回引用。真正要显示时再 `Load()` 或 `LoadAsync(token)`。先取到新图，再改节点，最后释放旧图。这样加载失败时原图还在。下面的代码从 App 线程启动，`pictureLease` 是页面持有的字段。

```csharp
var next = await imageRef.LoadAsync(sceneToken);
if (sceneToken.IsCancellationRequested)
{
    next.Dispose();
    return;
}

picture.Image = next.Value;
pictureLease?.Dispose();
pictureLease = next;
```

在退出页面时先把 `picture.Image` 设为 `null`，再释放 `pictureLease`。想排查图片到底打进了哪个文件，先看资源引用上的 `Id`、`Group` 和 `Bundle`。

[资源清单、图集和分包](../../../../../docs/资源构建.md)
