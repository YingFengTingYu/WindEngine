# 从 dev.100 升级到 dev.101

将应用和所有插件一起升级到 `0.1.0-dev.101`，重新编译依赖旧签名的代码。包内使用内部接口的驱动、平台和 Tracker 模块应与核心保持同版。打包后用 `build/verify-package-versions.ps1` 核对版本、提交、许可和说明，用 `build/verify-packages.ps1` 测试独立消费程序。

## 游戏代码

- `TriangleVertices`、`InputGamePadFrame` 和 `RenderEffectParameterSnapshot` 在三个目标框架下都有真实索引器。访问连续数据时对顶点和效果参数调用 `AsSpan()` 或 `AsReadOnlySpan()`。
- 字体覆写和 `UnicodeScalar.DecodeRune` 使用 `WindEngine.Text.Unicode.PortableRune`。在 .NET 8 和 10 上可与 `System.Text.Rune` 隐式互转。
- `DrawingContext` 直接读写 `Color`、`Font`、`DrawMode`、`ColorizeImages`、`LinearBlend`、`FastStretch` 属性。绘制模式传枚举值。
- 每个 `IRegistry` 都必须实现 `GetString` 和 `SetString`。区分缺失值和空串，写入失败时报告错误。存档格式由游戏使用流或序列化器处理。
- 移除了 `WindEngine.Buffer`、旧标志工具、通用内联数组和全局 `RandomNumbers`。需要可复现随机序列时由游戏持有 `MTRand` 实例。引擎内嵌的 NVorbis、SharpJson 和默认资源访问类已改为内部实现。自定义资源清单仍默认生成公开访问类。
- 使用 Spine 4.3 的项目应避免重复引用提供同名 `Spine` 类型的运行时。构建插件采用 MIT。播放包包含单独授权的 [Spine Runtimes](../src/animation/WindEngine.Animation.Spine/LICENSE)。

## 宿主和插件

- `Application` 构造函数接受更新频率或完整的 `FrameScheduleOptions`。宿主服务和窗口选项可以用对象初始化器设置可选项。检查宿主是否提供 `Storage` 与 `Audio`。
- `AppLoopWakeException` 表示回调已入队，唤醒失败后直接重试可能重复执行。`ResourceBindingCleanupException` 表示新视图已经生效，旧视图清理失败。新视图由绑定持有。
- 包外驱动可继承 `ComputeDevice` 并通过受保护成员访问原生资源。编译示例见 [Portable.cs](../tests/PackageContracts/Portable.cs)。
- 自定义加载器可同时实现 `IResourcePreparer`。`Plan` 和 `Load` 在所属线程执行。只有允许后台读取的数据源才设置正的 `WorkerBytes` 并提供 `Read`，线程受限的读取设为零。普通加载器的同步工作仍可能占用一帧。
- `ResourceRef<T>.Value` 是借用值。跨帧保存资源时持有对应的租约或句柄，释放后不要继续访问裸值。
- `AssetDelivery.PrepareAsync` 按当前目录快照中每个 bundle 的哈希验证缓存和安装副本。热更新后保留旧目录引用的文件。缓存损坏时优先回退到匹配的安装副本，必要时重新下载。离线且无有效副本时准备失败。
