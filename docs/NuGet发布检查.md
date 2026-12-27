# WindEngine 的 NuGet 发布检查

在 Windows 仓库根目录用 PowerShell 7.2 或更新版本运行。桌面检查使用 .NET 11 SDK 和 .NET 8、10 运行时。还原第三方依赖需要访问配置的包源。以下命令只在本地打包或验证。

## 两种检查范围

**推送和拉取请求**会触发[桌面工作流](../.github/workflows/package-contracts.yml)（限所列文件路径）。它打包 Windows、Avalonia、SDL2、SDL3 和通用模块，启用 SDK 的跨框架兼容检查。要在本地重现，请使用空的输出目录，以免混入其他版本的包。

```powershell
$feed = "artifacts/check-desktop"
& {
    $old = $env:EnablePackageValidation
    try {
        $env:EnablePackageValidation = 'true'
        ./build/pack-local.ps1 -Platforms Windows -Hosts Avalonia,SDL2,SDL3 -OutputDirectory $feed
    } finally { $env:EnablePackageValidation = $old }
}
./build/verify-release.ps1 -Desktop -Feed $feed
```

**准备发布**时，把同一提交、同一版本的全部候选包放到 `artifacts/packages`，或通过 `-Feed` 指定目录。执行以下命令。这个步骤也会检查桌面环境不能直接生成的平台包。

```powershell
./build/verify-release.ps1
```

完整检查要求每个基线包都在场。桌面检查要求包含 [desktop.txt](../tests/PackageContracts/desktop.txt) 列出的所有包。两种模式都会拒绝无基线的新包、不同版本混放、内部依赖缺失、仓库提交不一致及许可或说明文件异常。Spine 播放包单独核对运行时许可。

每次运行在 `artifacts/release-checks` 下新建独立项目和 NuGet 缓存，避免同版本旧包掩盖问题。可以用 `-Work` 指定临时目录。排查结束后可删除该次运行输出的目录。

## 评审 API 变更

[首份基线](../tests/PackageContracts/api)来自 `19677a52` 的 `0.1.0-dev.101`，共 59 个包、91 个程序集目标。检查器从包内 `lib` 和 `ref` 读取元数据，按程序集记录目标框架。共同签名只出现一次，特定框架的差异带路径前缀。纯工具包只登记包名和无库标记。工具命令行、原生 ABI 和运行行为仍要单独测试。

修改 API 后，先把完整候选包的快照写入新的空目录，再按包评审。预期的差异也会让 `git diff --no-index` 返回 1。

```powershell
dotnet run --project tools/PackageContracts -c Release -- snapshot artifacts/packages artifacts/proposed-api
git diff --no-index -- tests/PackageContracts/api artifacts/proposed-api
```

逐项检查接口和抽象类新增的实现要求、构造器、参数名和默认值、枚举常量、泛型约束、可空性及各框架差异。确认迁移办法后，仅更新批准的基线文件，与代码、升级说明一起提交。不要用桌面子集覆盖完整基线。新增桌面包时同步维护清单。

[跨包关系表](../tests/PackageContracts/api/friends.tsv)取授予内部访问权和实际程序集引用的交集，每行依次为授权包、友元包。它表明有使用内部接口的可能。从 dev.103 起，打包时为每组友元关系写入精确版本依赖。普通依赖继续使用最低版本。若直接引用覆盖了精确约束，随包导入的构建目标会检查每个目标框架实际选用的程序集，混用时报告 WIND001。也可单独检查已还原的游戏项目。

```powershell
./build/verify-resolved-packages.ps1 -Assets ../Game/obj/project.assets.json
```

## 验收内容

- 用独立项目编译 `.NET Standard 2.1` 调用方，保持同一份调用方程序集，分别在 .NET 8 和 10 运行。检查绘制、驱动、加载器和存储接口。另一个仅引用 NuGet 的应用验证图标、生命周期、资源构建、Spine、Cocos、音频和 Tracker。
- 两个运行时都读取[冻结样本](../tests/PackageContracts/fixtures)。样本由 dev.100 和 dev.101 分别写出，含设置、键值存档、资源目录和哈希命名的 bundle。`archive` 中的 `Badge` 和存档槽 `one` 均须读出 `00 01 7F 80 FF`。同时检查 Unicode、空值与不存在的槽。升级时保留旧样本，新增格式另建版本目录。游戏自己的 JSON 和 MessagePack 结构由各游戏验证。
- 直接提取[开发指南](开发指南.md)中标有 `lantern` 的代码块，依次编译窗口、语言资源和按钮示例。检查两个资源目录是否生成。CI 不打开交互窗口。
- 构造只有 .NET 10 签名变化的测试包，并模拟核心和 OpenGL 版本不同的还原结果。检查器必须报告预期的具体差异，并接受未变的接口和互不依赖的版本。

## 工具包选择

dev.102 移除了两个工具包各自携带的 `wind-assets`，核心包仍提供完整的默认字体和词典。脚本 `./build/measure-package-size.ps1` 以 MiB 统计压缩包大小。下表是本次打包实测值，不同 SDK 可能产生细微差异。

| 构建机 | WindEngine.Build | WindEngine.Pack |
| --- | ---: | ---: |
| dev.101 通用版 | 211.83 | 212.29 |
| dev.102 通用版 | 187.54 | 188.00 |
| win-x64 | 41.55 | 42.01 |
| win-arm64 | 37.96 | 38.42 |
| linux-x64 | 50.94 | 51.40 |
| linux-arm64 | 50.14 | 50.60 |
| osx-x64 | 47.15 | 47.62 |
| osx-arm64 | 45.97 | 46.43 |

常规项目继续引用通用包。构建机固定时，可以按**运行 dotnet 的电脑**选择专用包。在 Windows x64 上为 Android 构建也选 `win-x64`。macOS 专用包同时保留架构专用和通用的原生文件。各工具仍受原生依赖本身的平台支持范围限制。

```powershell
./build/pack-tool-host.ps1 -ToolHost win-x64 -Feed artifacts/tool-hosts
```

将该目录添加为额外的本地包源，用 `WindEngine.Build.win-x64` 替换项目中的 `WindEngine.Build` 并保留 `PrivateAssets="all"`。单独使用 CLI 时安装 `WindEngine.Pack.win-x64`，命令仍为 `windpack`。同一项目只选一种 Build 包。专用包使用独立的 ID 和目录，不参与通用发行集。桌面工作流检查六种文件清单，并在 Windows x64 安装工具、重建历史样本、编译指南示例。

## 本地复现完整验收（可选）

在装好对应 SDK 的 Windows 构建机上，从干净的提交运行命令。需要正常的移动和桌面工作负载、iOS Legacy、visionOS、Libnx、Vita、OpenOrbis、Tizen、Python、WP7.1 引用程序集和 Linux 交叉编译工具链所需的网络访问。单独安装的 Apple 工作负载可以通过 `DOTNETSDK_WORKLOAD_MANIFEST_ROOTS` 和 `DOTNETSDK_WORKLOAD_PACK_ROOTS` 指定。将 `WP71ReferenceAssemblies` 指向含 XNA 的 WP7.1 参考程序集目录。

```powershell
./build/pack-release.ps1 -Feed artifacts/candidate/packages
```

已有对应提交的整套包时加 `-UseExistingFeed`。脚本核对提交、执行完整验收，在包源的父目录生成 `WindEngine.<版本>.zip` 并输出 SHA-256。保留压缩包和校验值。更换候选版本时，用一个新目录，避免与之前的包混合。

## 用 GitHub Actions 构建并发布到 NuGet.org

[发布工作流](../.github/workflows/nuget-release.yml)在 GitHub 托管的 Windows 运行器上检出当前 `main` 提交，分别构建通用包（含 Web 和 [Bilibili Toy](platforms/BilibiliToy.md)）、Apple、Android、社区平台、Windows Phone 和 Linux 发布工具。CI 会下载并校验[特殊 SDK](../provenance/platform-toolchains.json)，WP7 镜像仅用于提取编译引用。无需在本机打包或预先创建 GitHub Release。

首次配置时，在 NuGet.org 的 [Trusted Publishing](https://www.nuget.org/account/trustedpublishing) 创建 GitHub Actions 策略。仓库填写 `YingFengTingYu/WindEngine`，工作流文件名填写 `nuget-release.yml`，环境填写 `nuget.org`。授权范围只勾选推送新包和新版本，分两行填写 `WindEngine` 和 `WindEngine.*`。在同名 GitHub 环境中设置 `NUGET_USER`，值为创建策略的 NuGet 用户名。环境只允许 `main` 分支和 `v*.*.*` 标签部署。发布作业通过 OIDC 获取短期凭据。

1. 更新版本文件、指南和示例，提交并推送到 `main`。普通分支推送不会发布。
2. 在 Actions 中打开 **Build and publish NuGet packages**，从 `main` 手动运行，填写与 `Directory.Build.props` 完全一致的版本。默认只构建和验收，产物在 `verified-release`。勾选 **Create a GitHub release and publish to NuGet.org** 会正式发布。也可以直接推送匹配的新标签（如 `v0.1.0-preview.1`）触发正式发布，两种方式任选其一。开发版本只能手动验收。
3. 六组全部通过后，CI 合并各组产出的包，检查提交、版本、依赖、许可证、公共 API 和消费测试。发布时自动创建 GitHub Release，版本带预发布后缀时标记为预发布。附件为 `WindEngine.<版本>.zip`，说明中记录 SHA-256。独立发布作业重新下载、核对并解压同一份附件，最后才申请 NuGet 短期凭据并推送。

构建期间请保持 `main` 不变。如果已创建 Release，上传中途失败，等已接收的包完成索引后选择 **Re-run failed jobs**，保留原构建产物。工作流逐项比较同版本包内的文件，忽略 NuGet.org 追加的仓库签名，只跳过内容相同的包。若内容不同，停止发布并调查，不能覆盖已发布版本。

## 兼容性边界

- 0.1.0-preview.1 的 Windows Legacy 和 WP7 宿主需要从源码构建。转换使用手柄索引器的现代客户端时，请使用此标签之后修复了 `InputGamePadFrame` 索引器的宿主源码。该版本 `WindEngine.Graphics.Xna` 包内的 WP7 核心库也缺少这个索引器。受影响的项目请引用修复后的 XNA 源码项目。
- dev.102 对存储、资源交付和应用入口补充了可空标注。虚拟宿主允许缓存或内容目录为空。自定义存储的 `Flush()` 返回 false 时，`KeyValueUserData.Write` 会抛出 `IOException`。
- dev.103 的 `AppHostServices` 构造器只接收图形、输入、注册表和光标回调。将其余参数移至对象初始化器，例如 `new AppHostServices(driver, input, registry, setCursor) { Audio = audio }`。Windows 和 SDL 的窗口配置同样只保留标题、存储目录，其他选项仍沿用原默认值，例如 `new WindowOptions(title, storage) { Width = 1280, Height = 720 }`。旧宿主需要重新编译。
- dev.104 将 Android、iOS、Mac Catalyst、macOS、tvOS、visionOS 和 UWP 的可选宿主参数改为属性初始化，例如 `new AndroidHostOptions { Width = 960, Height = 540 }`。保留各平台原有默认值。UI、字体、输入、图形与宿主接口已标出可空返回值、可选事件和回调。
- 资源目录是只读快照。原来的数组长度访问改为 `Count`，编辑时请构建新的目录。缓存损坏的回退策略见[资源构建](资源构建.md)。设置的快照和损坏恢复见[开发指南](开发指南.md)。
- dev.103 扩充了资源、音视频、图形和输入等接口的可空标注。资源查找失败时 `TryGet` 输出为空，成功分支可直接使用。浏览器未保存的字符串设置、尚未解码的视频帧和已无空闲声道时申请的音效实例都可能为空。
- `Game.content` 的目录快照固定条目位置。每次准备资源时都按所请求快照的哈希校验实际字节，允许热更新和本地版本并存。下载修复写入独立缓存。追加发布前重新校验拟复用的内容，损坏的条目从输入源重新追加。打开新快照后才能读到修复后的条目。
- dev.100 样本由 `6a33f77c` 的工具和存储实现写出，dev.101 样本来自 `19677a52`。两者的资源字节相同，设置中的关卡号分别为 16 和 17。两个版本都在 .NET 8 和 10 下独立读回。
