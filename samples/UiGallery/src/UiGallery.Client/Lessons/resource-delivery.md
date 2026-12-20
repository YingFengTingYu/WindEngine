## 观察贴图何时离开内存

进入预览时，Gallery 已持有一份信标贴图。点「借用一份」，租约增至 2。第一次归还后仍能看到图片，第二次归还后只剩目录条目。重新借用会再次加载。

Debug 默认显示加载和复用次数，借用已加载的图片只增加复用次数。Release 默认关闭统计。要查看加载耗时，在入口项目的构建参数中加入 `-p:WindEngineResourceDiagnostics=Detailed`。

<!-- preview -->

```csharp
var beacon = Resources.Get<Image>(new ResourceId("ui.gallery", "Beacon"));
var record = beacon.CaptureResidency();
var stats = record.Statistics;
Console.WriteLine($"租约 {record.LeaseCount}，纹理 {record.ResidentTextureBytes} 字节");
if (Resources.DiagnosticsLevel == ResourceDiagnosticsLevel.Detailed)
    Console.WriteLine($"加载 {stats.LoadCount} 次，最慢 {stats.MaxLoadTime.TotalMilliseconds:0.00} ms");
```

查询快照不会触发上传。把包名和资源 ID 换成自己项目里的值，在场景退出后查询一次。如果租约仍然存在，可以先检查 `PreloadLeaseCount`，确认预加载句柄是否已释放。图集子图共享父页，纹理字节数记在父页上。

## 先装哪些内容

启动画面、字体和首场景依赖放入首包。把后续关卡、大贴图、语音或视频分到其他 bundle。`bundles.rules` 可以按 `group` 匹配文件，`startup` 写首发必需的 bundle。相关内容有独立更新周期时，可再拆成不同 package。

大量小图放图集时，图片 ID 仍作为加载入口。构建器处理页图尺寸、padding 和子图数据。用支持的 `format` 为目标设备选择压缩编码。超出纹理限制的大图可以分页。需要提前载入下一关时先预取资源依赖，再创建 UI 或 GPU 对象。

## 用媒体目录试一次分包

打开 [media.pack.json](../../../assets/media/media.pack.json)。`Chime` 和 `Theme` 的组名是 `audio`，`PreviewClip` 的组名是 `video`。规则按组名匹配，分别生成名为 `audio` 和 `video` 的 bundle。`startup` 只列 `audio`，因此初次安装可以先保留声音，把影片推迟到进入视频页时准备。

这里有三件不同的事。`PrepareAsync` 让内容文件在本地可读，`MountAssetCatalog` 让资源管理器看见目录，`Load` 才让应用取得运行时对象。拿到 catalog 只能说明知道资源在哪里。若打开影片仍失败，检查视频所在的 bundle 是否已经就绪。

## 装载一个内容快照

`AssetDelivery.OpenAsync` 可选 `Offline`、`OnDemand` 或 `CheckForUpdates`。联机方式要有客户端、远端目录和可写缓存。先读到 catalog，再准备启动或指定 bundle，然后由 `Resources.MountAssetCatalog` 将相同快照作为存储挂入当前应用。依赖其他 package 时，把已打开的依赖快照传给 `importedPackages`。

| 策略 | 打开目录时会做什么 |
| --- | --- |
| `Offline` | 从缓存或安装内容读取。缺少所需文件时报告失败 |
| `OnDemand` | 优先读取已有目录，按需从远端补齐缺失内容 |
| `CheckForUpdates` | 打开时取远端目录，按新目录准备启动内容 |

切换版本前先停止旧场景使用资源并释放租约。共享对象持有租约期间，依赖也必须留着。退出或卸载时调用 `Unmount`，最后释放内容快照。开发中可以先用完整的本地包跑通，再分别试首包、缺包与离线启动。

## 进关前把一组资源预热

从某个资源引用调用 `BeginGroupPreload()`，每次加载画面更新时推进一点，直到 `Advance` 返回 `true`。预算用于分帧，单个资源的读取或上传仍可能超过它。场景取得自己的租约之后，就能释放预热对象。

```csharp
// 进入加载页时创建并保存到字段。
preload = assets.LevelBackground.BeginGroupPreload();

// 在加载页的 OnUpdate 里调用。
if (preload.Advance(TimeSpan.FromMilliseconds(2)))
{
    backgroundLease = assets.LevelBackground.Load();
    preload.Dispose();
    preload = null;
    EnterLevel();
}
```

只预热单个引用及其依赖，可以用 `BeginPreload()`。退出加载页时也要释放尚未完成的预热。

## 按需下载一个关卡

如果资源可以在线更新，先打开内容快照，再用 `PrepareAsync` 拉取这关的 bundle。`levelBundle` 是规则定义的逻辑 bundle 名，例如 `level-2`，磁盘上的文件则按哈希命名。`contentUrl` 是以斜杠结尾的绝对目录 URI。示例假定宿主已提供 `Storage.ContentHttpClient` 和可写内容目录，否则要传入 `client` 并配置存储。策略类型位于 `WindEngine.Assets.Delivery`。`delivery` 要留到卸载资源包为止。

```csharp
var delivery = await Storage.OpenContentAsync(
    "maps", "maps.catalog", Resources.InstalledAssets,
    AssetNetworkPolicy.OnDemand, remoteDirectory: contentUrl,
    cancellation: sceneToken);
try
{
    await delivery.PrepareAsync([levelBundle], sceneToken);
    sceneToken.ThrowIfCancellationRequested();
    Resources.MountAssetCatalog("maps", "maps.catalog", delivery);
    mapDelivery = delivery;
}
catch
{
    delivery.Dispose();
    throw;
}
```

断网版把策略换成 `Offline`。退出关卡并释放所有租约后，再 `Resources.Unmount("maps")` 和 `mapDelivery.Dispose()`。

验证时分别试完整安装、仅首包并联网、已缓存后断网。若 `Unmount` 报告包仍在使用，检查是否还持有租约、未完成的加载或预热对象。浏览器版 Gallery 的按需加载由 [网页宿主](../../../platforms/UiGallery.Web/video-bundle.mjs) 保留下载的字节，和这里的文件缓存示例分开处理。

[资源条件、图集和命令](../../../../../docs/资源构建.md) · [资源构建与租约](resources)
