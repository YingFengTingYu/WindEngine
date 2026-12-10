## 先装哪些内容

启动画面、字体和首场景依赖放入首包。把后续关卡、大贴图、语音或视频分到其他 bundle。`bundles.rules` 可以按 `group` 匹配文件，`startup` 写首发必需的 bundle。相关内容有独立更新周期时，可再拆成不同 package。

大量小图放图集时，图片 ID 仍作为加载入口。构建器处理页图尺寸、padding 和子图数据；用支持的 `format` 为目标设备选择压缩编码。超出纹理限制的大图可以分页。需要提前载入下一关时先预取资源依赖，再创建 UI 或 GPU 对象。

## 装载一个内容快照

`AssetDelivery.OpenAsync` 可选 `Offline`、`OnDemand` 或 `CheckForUpdates`。联机方式要有客户端、远端目录和可写缓存。先读到 catalog，再准备启动或指定 bundle，然后由 `Resources.MountAssetCatalog` 将相同快照作为存储挂入当前 App。依赖其他 package 时，把已打开的依赖快照传给 `importedPackages`。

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

如果资源可以在线更新，先打开内容快照，再用 `PrepareAsync` 拉取这关的 bundle。下面的 `levelBundle` 是构建后的 bundle 名。`delivery` 要留到卸载资源包为止。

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

[资源条件、图集和命令](../../../../../docs/资源构建.md) · [资源构建与租约](resources)
