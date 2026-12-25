# WindEngine.Hosts.Avalonia

将一个 WindEngine 游戏嵌入 Avalonia 控件。宿主面向 .NET 8 和 .NET 10，引用 Avalonia 12.2.2 和 WindEngine.Graphics.OpenGL。窗口、布局、消息循环和最终合成都由 Avalonia 管理。

## 运行示例

在仓库根目录运行 [Hello.Avalonia](../../../samples/Hello/hosts/Hello.Avalonia)。拖动风筝或按方向键移动，用窗口顶部的按钮暂停、恢复和重置。底部的操作提示是叠加在引擎画面上的 Avalonia 控件。

```powershell
dotnet run --project samples/Hello/hosts/Hello.Avalonia
```

## 嵌入现有应用

在 Avalonia 入口项目中引用与游戏同版本的 `WindEngine.Hosts.Avalonia`，入口继续使用自己的 Avalonia 平台包和主题。示例窗口使用以下布局。

```xml
<Grid xmlns="https://github.com/avaloniaui"
      xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
      xmlns:wind="using:WindEngine.Hosts.Avalonia">
    <wind:WindEngineView x:Name="GameView" LogicalWidth="960" LogicalHeight="540" />
    <TextBlock Text="预览" Margin="12" HorizontalAlignment="Left"
               VerticalAlignment="Top" IsHitTestVisible="False" />
</Grid>
```

在窗口的 `InitializeComponent()` 之后注册工厂。`MyGame` 继承 `WindEngine.App.Application`，将服务传给基类构造器。

```csharp
GameView.Start(services => new MyGame(services));
```

每个控件默认使用独立的 `MemoryRegistry` 和基于它的 `GameStorage.UserData`。同一控件重新挂载后仍能读取这些数据，关闭应用后数据会丢失。需要持久化时，可在工厂中传入引擎的目录存储，保留宿主传入的图形、输入和循环。

```csharp
var storage = GameStorage.InDirectory(saveDirectory);
GameView.Start(services => new MyGame(services with
{
    Storage = storage,
    Registry = new UserDataRegistry(storage.UserData)
}));
```

这两个存储类型位于 `WindEngine.App.Storage`。例如，可以通过 Avalonia 的 `StorageProvider.OpenFolderPickerAsync` 选择目录，用 `TryGetLocalPath()` 得到本地路径。用户取消或平台只返回虚拟目录时保留内存存储。

## Linux 桌面入口

`WindEngineView` 依赖 Avalonia 提供 OpenGL 上下文。部分 X11 环境中 GLX 初始化失败或驱动被 Avalonia 排除。使用 `Avalonia.Desktop` 时，可在启动桌面生命周期之前保留 GLX 优先级，再尝试 EGL。已有 `X11PlatformOptions` 的应用可直接调整其中的 `RenderingMode`。

```csharp
var builder = AppBuilder.Configure<App>().UsePlatformDetect();
if (OperatingSystem.IsLinux())
    builder.With(new X11PlatformOptions
    {
        RenderingMode = [X11RenderingMode.Glx, X11RenderingMode.Egl, X11RenderingMode.Software]
    });
return builder.StartWithClassicDesktopLifetime(args);
```

EGL 需要系统的 EGL / GLES 运行库。如果最终只剩软件界面渲染，Avalonia 可以显示普通控件，但无法给游戏视图提供所需的 GL 上下文。引擎控件不会改写应用全局的渲染选项。

## 平台能力

平台服务只通过 Avalonia 的公共接口接入。控件不创建原生窗口或额外的图形上下文。

| 引擎能力 | 实现与限制 |
| --- | --- |
| 绘制与调度 | `OpenGlControlBase` 提供 GL 函数入口和帧缓冲，`Dispatcher` 唤醒每个视口的 `AppLoop`。外层应用负责窗口和全屏。 |
| 视口与输入 | 使用控件尺寸、`RenderScaling`、`InsetsManager` 和 `InputPane` 计算像素尺寸、安全区和键盘遮挡。支持键鼠、滚轮、触摸、指针捕获及系统和自定义光标。 |
| 文本 | `TextInputMethodClient` 提供组合文本、提交、光标位置和周边文本，支持双向同步选区。异步复制、剪切和粘贴使用 `TopLevel.Clipboard`。 |
| 语言与资源 | 从 `PlatformSettings.PreferredApplicationLanguage` 读取语言。由引擎加载 `wind-assets` 或 `Game.content`。 |
| 系统交互 | `StorageProvider` 负责单文件打开和保存，`Launcher` 打开 HTTP(S) 链接。文件选择能力取决于当前 Avalonia 后端。 |
| 提示与通知 | 异常提示和运行期提醒使用窗口内的 `WindowNotificationManager`，需要提供通知样式的主题。支持点击提醒返回载荷，应用退出后不投递。 |
| 未接入 | 音频输出、麦克风、语音服务、原生视频后端、实体手柄与振动、重力传感器、系统级后台通知。 |

## 输入框

游戏中的 `UiTextInputNode` 负责编辑、校验和撤销。控件通过 `ITextInputEditHandler` 把输入法选区变化交回引擎，选区的 UTF-16 边界会避开代理对中间的位置。密码框不公开周边文字和选区，并请求关闭输入建议。原生编辑菜单的全选、复制、剪切、粘贴沿用引擎的权限判断。

多行、回车键类型、输入建议、自动大写和键盘类型会映射到 Avalonia 的输入提示。电话与小数共用数字键盘，自动纠正与输入建议不能独立指定。Avalonia 12.2.2 的公开接口没有独立的任意区间替换回调，替换通过修改选区和提交文字完成。软键盘是否遵守这些提示取决于平台。

编辑外部 Avalonia `TextBox` 时，游戏失去键盘焦点并释放按键。重新点击游戏控件或调用 `GameView.Focus()` 可继续操作游戏。

## 调度和生命周期

- 每个控件有自己的游戏实例、输入队列和 `AppLoop`。从 Avalonia UI 线程调用控件方法。工厂在首个可用的 GL 帧内执行，完成首帧后触发 `Started`。
- 工具栏操作可以在 `Started` 之后使用 `await GameView.InvokeAsync(game => ((MyGame)game).Reset())`。操作排到 GL 回调中执行。避免在 UI 线程同步等待返回的任务，也不要在普通按钮回调里直接操作图形资源。
- `Pause()` 暂停模拟，保留当前实例。调整布局或处理异步工作时仍可调用 `OnDraw` 重绘。隐藏控件或父级时停止连续帧，恢复显示或调用 `Resume()` 后从当前时间继续。
- 控件失焦时清空按键和指针状态。点击控件可获取键盘焦点，拖动会捕获指针。鼠标和触摸位置先按缩放比例换成像素，再由引擎视口映射到逻辑坐标。
- 从可视树移除控件会释放实例。重新挂载或 GL 上下文丢失后恢复时会再次调用工厂。需要保留进度的页面可以保持控件挂载并切换 `IsVisible`，或将状态保存在控件外。
- `Stop()` 请求结束当前实例并清除工厂。`Application.RequestExit()` 也只结束对应的游戏。收到 `Stopped` 后可再次调用 `Start`。控件不改变外层窗口尺寸或全屏状态。

## 图形要求与验证

只使用 Avalonia 的 `OpenGlControlBase`。根据实际上下文选择 OpenGL 或 OpenGL ES，将画面直接绘制到 Avalonia 提供的帧缓冲。若合成器无法创建兼容的 GL 上下文，游戏不会启动，可查看 Avalonia 的 OpenGL 日志。没有软件渲染、独立 ANGLE 或其他图形 API 回退路径。

以下测试需要图形桌面和可用的 GL 驱动。测试会读取两个控件的帧缓冲像素，覆盖降分辨率渲染、输入、暂停时缩放、后台任务唤醒、重新挂载和退出。

```powershell
dotnet run --project samples/Hello/hosts/Hello.Avalonia -- --smoke
dotnet run --project tests/WindEngine.Tests.Avalonia
# Windows 另测桌面 OpenGL
dotnet run --project tests/WindEngine.Tests.Avalonia -- --wgl
```
