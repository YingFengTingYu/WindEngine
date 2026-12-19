# GNM 压缩纹理对照


[preview.4 的 Flipside 对照](evidence/flipside-preview.4.json)使用 [Flipside b807e46](https://github.com/YingFengTingYu/FlipsideReloaded/tree/b807e4616427deede6cda5ddba7d7d2cb1243647) 的 RGBA8 清单，未重新编码 BC7。12 张图集、1920 × 1080 标题和比赛回读、GPU 特效零回退、双人第一关结果 `239D3D68` 均通过。复用同一份 `Flipside.catalog` 运行[无图形对照](evidence/flipside-simulation.txt)，两根车轴和四个车轮的 2660 个逻辑帧全部与参考结果一致，[客体退出码](evidence/flipside-simulation.json)为 0。
使用 [NativeAOT_OpenOrbis](https://github.com/YingFengTingYu/NativeAOT_OpenOrbis) 的社区目标 `net11.0-openorbis`。在 shadPS4 v.0.21.0 SDL 上运行过。**PS4 真机未验证**。

## 运行

已安装系统 workload 时，在 WindEngine 根目录用 PowerShell 7.3 以上运行以下命令即可发布 C# 程序。普通应用通过 NuGet 自动获得原生目标，测试项目使用源码引用并导入同一份 targets。

```powershell
dotnet publish ./tests/OpenOrbisGnmBc -p:OpenOrbisFormat=Eboot
```

完整对照还需要独立版 SDK 的工具链（含 `llvm-ar`、`llvm-readelf`）和配套的 shadPS4。把 `$sdk` 改为通过预览 ZIP 的 `install.ps1 -WithEmulator` 安装的独立目录。脚本在子进程里给纯 C 对照准备环境，托管程序使用当前终端选中的 `dotnet`。模拟器采用隔离配置和回读选项，不修改日常使用的配置。

```powershell
$sdk = 'C:/OpenOrbis'
./tests/OpenOrbisGnmBc/test.ps1 -Port $sdk -NegativeControl
```

可选的 NuGet 验收再执行一次 `dotnet new openorbis`、`dotnet add package WindEngine.Graphics.Gnm`、`dotnet publish`。临时项目只复制本目录的 `Program.cs`，先单独检查驱动，再添加 `WindEngine.Build` 和测试资源重新发布。脚本验证两个包的 SHA-512 均与本地源一致，并从默认的 `BcGame.pkg` 解包执行。需要 OpenOrbis SDK 11.0.1-preview.2 或更高版本。打包工具需要 .NET 10 运行时。源码有变化时换一个未在缓存中使用过的版本号。

```powershell
$version = ([xml](Get-Content ./Directory.Build.props -Raw)).Project.PropertyGroup.Version
./build/pack-local.ps1 -Platforms PS4
./tests/OpenOrbisGnmBc/test.ps1 -Port $sdk -PackageVersion $version -NegativeControl
```

[preview.4 的包回归](evidence/preview.4.json)覆盖八种格式。两组分辨率下的 56 和 70 个采样点都与原生读回一致。与独立计算值比较，第一组的 BC2 有一个通道误差为 1，其余 55 个采样点完全匹配。

## 检查内容

[原生程序](Control/probe.c)根据端点和索引构造块，[C# 程序](Program.cs)使用固定测试向量。两者分别运行并将完整 RGBA8 帧写入自己的数据目录。两者共用[设备实现](../../src/graphics/WindEngine.Graphics.Gnm/Native/wind_gnm.c)。每行依次对应 BC1、BC2、BC3、BC4、BC5、BC6H UFLOAT、BC7、BC6H SFLOAT。

![八种格式的模拟器帧回读](evidence/frame.png)

| 列 | 输入与判定 |
| --- | --- |
| 第一列 | 5 × 7，四个块各采样一次。C# 构造 `AssetBundle` 和资源目录，用 `ResourceManager`、`ImageResourceLoader` 加载。2 × 3 的小 mip 放在基级之前，核对偏移、基级选择、通道和 BC1 透明像素 |
| 第二列 | 在四块交界处做双线性采样，逐通道比较平均值 |
| 第三列 | 1 × 1，检查小于一个块的纹理 |
| 第四列 | 257 × 131，仅填充最后一个块。检查行填充、边缘采样和 GNM 页对齐分配量。8 字节块占 49,152 字节，16 字节块占 81,920 字节 |

后两列用 `IAssetTextureDriver` 直接上传，输入偏移为 3，返回后立刻清空源数组。C# 同时检查错误的大小、行距和偏移、截断数据、无效映射、写入、渲染目标、内存释放以及普通 RGBA8 的行复制。有效单级和多级资源均返回 `Native`，不接受独立的 BC sRGB 或 BC4/5 SNORM 编码。映射依据见[引擎编码表](../../src/WindEngine/Textures/Formats/TextureFormatInfo.cs)与[模拟器格式表](https://github.com/shadps4-emu/shadPS4/blob/11557f2eb60b3b00712c8887c30852de7615d6df/src/video_core/renderer_vulkan/liverpool_to_vk.cpp#L736-L769)。

同一程序带 `--mips` 运行时，使用 1920 × 1080 VideoOut。RGBA8 和八种 BC 编码各用一条 67 × 33 至 1 × 1 的七级链，反向排列源数据。分别改变每个矩形的 UV 导数，从 GPU 读回 63 个不同级别的样本，再检查一次半级三线性混合及六个裁剪内、裁剪外和恢复后的点。两次运行还会比较完整帧的 SHA-256。见[1080p 汇总](evidence/mips/summary.json)和[托管回读](evidence/mips/mips.txt)。

新一轮运行的 1080p [原生](evidence/mips/mips-control.json)、[源码 C#](evidence/mips/mips.json) 和 [NuGet 模板 PKG](evidence/mips/mips-package.json) 均记录客体退出码 0。下文保留早期 720p 和游戏回放证据，游戏图集无需为此测试重新编码。

[汇总](evidence/summary.json)记录每个程序的 56 个采样，55 个精确一致。BC2 的双线性 alpha 为 161，四个端点的均值为 161.5，与取整到 162 的参考值相差 1。原生、源码引用和包引用三次运行的 1280 × 720 RGBA8 帧逐字节一致。关闭 GPU 回读后，同一份原生和托管镜像均按预期以 2 退出。固定版模拟器记录客体状态后以 `0x80000003` 结束，日志分别记录宿主与客体状态。

- [原生对照](evidence/control.log)和[原生反例](evidence/control-disabled.log)
- [托管资源与像素](evidence/managed.log)、[托管反例](evidence/managed-disabled.log)、[ELF 和指令审计](evidence/audit.log)
- [纯 NuGet 消费](evidence/package.log)、[包引用审计](evidence/package-audit.log)

同一份托管程序使用 `--limits` 运行[边界检查](evidence/limits.log)。四组尺寸为 4096 × 1、1 × 4096、2947 × 1025 和 4096 × 4096。每张纹理只填最后一个块，上传后清空源数组，触发 GC 再绘制。检查页对齐后的分配量、释放后的内存计数以及最后一个像素的值。8 种格式的 32 次回读均与预期完全一致，[客体退出码为 0](evidence/limits.json)。

使用 `-PackageVersion` 时，[输入脚本](make-inputs.ps1)生成 8 × 8 的 TGA、PFM 和资源清单。第二次发布使用实际的[图像编码器](evidence/encoders.log)，每张纹理带四级 mip。客体从 `/app0/wind-assets` 读取目录和数据，检查编码、级数和采样颜色。两张 BC6H 的源 RGB 为 (0.25, 2, 0.5) 和 (-0.25, 2, 0.5)。RGBA8 颜色附件将超出范围的值限制在 0 到 1。此次 [8 个像素](evidence/packed.log)均与预期完全一致。另见[发布审计](evidence/packed-audit.log)及[退出码](evidence/packed.json)。

## Flipside 对照

三次实际运行均使用 12 张 2048 × 2048 的单级图集，在第 2660 个逻辑帧完成比赛。胜者为玩家 0，分数为 1331，终局校验值为 `239D3D68`。均捕获标题与比赛画面，音频混合有非静音数据，比赛后回到标题。GPU 特效回退均为 0 次。

| 图集编码 | 基级合计 | 4 MiB / 16 MiB 直接内存分配次数 | 客体退出码 | 日志 |
| --- | ---: | ---: | ---: | --- |
| [RGBA8](evidence/flipside/rgba8888.json) | 192 MiB | 1 / 17 | 0 | [回放](evidence/flipside/rgba8888.log) |
| [BC3](evidence/flipside/bc3.json) | 48 MiB | 18 / 0 | 0 | [回放](evidence/flipside/bc3.log) |
| [BC7](evidence/flipside/bc7.json) | 48 MiB | 18 / 0 | 0 | [回放](evidence/flipside/bc7.log) |

BC3 和 BC7 的基级比 RGBA8 小 75%。分配次数取自本次运行的模拟器日志，含其他同尺寸的分配。实际分配次数可能随绘制时序变化。游戏仓库默认仍使用 RGBA8。

### 复现

使用 [FlipsideReloaded 的 PS4 回放](https://github.com/YingFengTingYu/FlipsideReloaded/tree/main/tests/Flipside.PS4.Replay)和本地引擎包。游戏和素材另行准备。保持游戏目录与 WindEngine 平级，以便还原本地包。运行 `check-flipside.ps1` 需要能加载游戏的 .NET 10 引擎程序集的 PowerShell 7.6 以上。

已有可信的 BC7 构建目录时，可只重建程序和 PKG。下面的 `$assets` 指向上次回放的 `Flipside.Game` 中间文件。检查脚本会校验实际启动镜像和 PKG 的哈希，再读取解出的资源及按 Title ID 隔离的画面。

```powershell
$assets = (Resolve-Path '../Flipside/artifacts/previous/game/build/obj/Flipside.Game/release/wind').Path
$out = Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid().ToString('N'))
../Flipside/tests/Flipside.PS4.Replay/test.ps1 -Sdk $sdk -WindEngineVersion $version -Test Game -PackedAssets $assets -Out $out
./tests/OpenOrbisGnmBc/check-flipside.ps1 -Game "$out/game" -Encoding bc7
```

要从源素材对照三种编码时再运行以下步骤。代码只修改临时副本的资源清单，三次都会重新编码。

```powershell
$check = (Resolve-Path ./tests/OpenOrbisGnmBc/check-flipside.ps1).Path
$base = Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid().ToString('N'))
$original = $env:FlipsideContentRoot
Push-Location ../Flipside
try {
    foreach ($format in 'rgba8888','bc3','bc7') {
        $out = "$base/$format"
        $env:FlipsideContentRoot = "$base/assets-$format"
        [void][IO.Directory]::CreateDirectory($base)
        Copy-Item -LiteralPath ./assets -Destination $env:FlipsideContentRoot -Recurse
        $file = "$env:FlipsideContentRoot/flipside.pack.json"
        $manifest = [IO.File]::ReadAllText($file)
        $manifest = $manifest.Replace('"textureFormat": "rgba8888"', '"textureFormat": "' + $format + '"')
        [IO.File]::WriteAllText($file, $manifest)
        ./tests/Flipside.PS4.Replay/test.ps1 -Sdk $sdk -WindEngineVersion $version -Test Game -Out $out
        & $check -Game "$out/game" -Encoding $format
    }
} finally {
    $env:FlipsideContentRoot = $original
    Pop-Location
}
```

检查实际发布的 `Flipside.catalog`、图集分配大小、游戏镜像、标题和比赛画面、模拟器退出状态及比赛结果。脚本从客体日志读取 1280 × 720 或 1920 × 1080 的实际输出尺寸，核对两次抓帧的像素数、RGBA8 元数据、字节数和 SHA-256。Flipside 回放脚本加 `-FullHd` 可测 1080p。两张画面的散列会随绘制时序变化，不进行跨回放像素比较。资源清单里的基级总字节数不包含运行时的其他分配，也不代表峰值占用。
