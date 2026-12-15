## 先做一次加载和释放

预览显示的是 `ui.gallery:Beacon`。点「释放租约」，图片消失，记录里出现 `Dispose`。再点「加载贴图」，相同 ID 的图片重新出现。对比下表，先弄清代码现在拿到的是什么。

<!-- preview -->

| 对象 | 含义 | 使用时机 |
| --- | --- | --- |
| `ResourceId` | 包名与资源 ID 的组合 | 在不同包里区分同名图片 |
| `ResourceRef<Image>` | 已挂载目录里的一项 | 查看 `Id`、`Group`、`Bundle` 或发起加载 |
| `ResourceLease<Image>` | 本次加载取得的使用权 | 节点或场景使用图片期间持有 |
| `lease.Value` | 可以交给绘制 API 的 `Image` | 在租约有效期间读取，释放交给租约 |

## 在 Beacon 里加入一张 PNG

先跑通[第一个 2D 游戏](start-2d)。把 [信标 PNG](../../../assets/beacon.png) 复制到 `Beacon/assets/beacon.png`。也可以用自己的透明 PNG，文件名和大小写要与清单一致。

保留 `assets/main.pack.json` 中已有的 `Controls`，给 `resources` 数组增加一项。完成后整个文件如下。

```json
{
  "package": "beacon",
  "namespace": "Beacon.Client",
  "class": "BeaconResources",
  "resources": [
    { "id": "Controls", "group": "intro", "type": "wind.binary", "source": "controls.txt" },
    { "id": "Beacon", "group": "sprites", "type": "wind.image", "source": "beacon.png" }
  ]
}
```

`source` 相对清单，`WindResource Include` 相对客户端项目。起步项目已引用 `WindEngine.Build` 并声明 `LogicalName="beacon.catalog"`。在 Beacon 根目录执行 `dotnet build Beacon.slnx`，构建器生成资源访问类，把目录和内容文件放进输出的 `wind-assets`。

## 让图片跨帧存活

在 `FirstGame.cs` 顶部加 `using WindEngine.Graphics.Imaging;`。`WindEngine.Resources` 已在起步项目中导入。下面的四段分别放到注释标明的位置。

```csharp
// FirstGame 字段
private ResourceLease<Image>? beaconLease;

// OnInitialize 中，紧接已有的 MountAssetCatalog 之后
beaconLease = new BeaconResources(Resources).Beacon.Load();

// OnDraw 末尾，bounds 沿用这个方法开头的局部变量
var sprite = beaconLease!.Value;
graphics.DrawImage(sprite, bounds.X + 24, bounds.Y + 60, 100, 128);

// OnDispose 中
beaconLease?.Dispose();
```

运行后左上提示下方应多出一张信标图。提示文本可以在加载方法里解码并释放原字节，图片则要一直用到绘制。若把图片租约写成 `OnInitialize` 内的 `using var`，方法结束它就已释放。接着试试[旋转这张图](drawing-2d)。

## 对照 Gallery 的完整清单

<!-- code -->

这里的包名是 `ui.gallery`，类名为 `GalleryResources`。在 [GalleryApp](../GalleryApp.cs) 里查找 `MountAssetCatalog`，再到 [ResourcePreview](../GalleryDemos.Modules.cs) 看页面如何加载与卸载。不要把这份清单直接覆盖到 Beacon，否则原来的 `Controls` 和类名就对不上了。

## 异步替换一张正在显示的图

`imageRef` 是待加载图片的引用，`picture` 是 `UiImageNode`，`pictureLease` 由页面持有。在应用线程启动加载。先取得新租约，成功后再替换原图，这样读取失败时仍能显示旧图。

```csharp
var next = await imageRef.LoadAsync(sceneToken);
if (sceneToken.IsCancellationRequested)
{
    next.Dispose();
    return;
}
var old = pictureLease;
pictureLease = next;
picture.Image = next.Value;
old?.Dispose();
```

离开页面时取消请求，先把 `picture.Image` 设为 `null`，再释放 `pictureLease`。若允许连续换图，要取消上一请求或核对请求编号，防止较慢的旧结果覆盖新选择。

[图集与分包](resource-delivery) · [异步取消](async) · [资源清单与构建](../../../../../docs/资源构建.md)
