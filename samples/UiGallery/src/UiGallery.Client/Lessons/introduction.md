## 从按下右键到画出下一帧

在 [2D 练习](start-2d)里按住右方向键，绿色方块会往右走。这个动作经过三个项目。你可以先看预览，之后按这条路线读源码。

| 文件 | 负责什么 | 试着改什么 |
| --- | --- | --- |
| `platforms/Beacon.Windows/Program.cs` | 打开窗口，选择图形后端，把宿主服务交给游戏 | 把窗口改成 1280 × 720 |
| `src/Beacon.Client/FirstGame.cs` | 接收按键，在更新时推进位置，绘制方块和文字 | 把地面从画面高度的 3/4 移到 2/3 |
| `src/Beacon.Simulation/PlayerMotion.cs` | 用方向和秒数计算下一步的位置 | 把每秒移动的距离减半 |

这样分工以后，换宿主时可以复用画面和玩法。测试移动规则甚至不需要开窗口。向 `Move` 传初值 0.5、方向 1、时间 0.2 秒，结果约为 0.61。

## 代码写在哪里

`FirstGame` 派生自 `WindEngine.App.Application`。入口把 `AppHostServices` 传给它，基类提供 `Input`、`Resources`、`Render`、`UI` 等服务。用 `OnInitialize` 连接服务并准备资源，`OnUpdate` 改状态，`OnDraw` 画出当前画面，`OnDispose` 解除订阅并释放持有的对象。

课程里的 `app` 指正在运行的应用实例。在 `FirstGame` 的实例方法里，`app.Render` 可以直接写成 `Render`。`graphics` 或 `g` 是这次绘制拿到的 `DrawingContext`。带路径的代码框按文件保存，其余片段要放进对应的回调。

## 选一条路线

- 第一次使用引擎，先[配置开发环境](development)，完成 [2D 游戏](start-2d)。接着[给它装一个按钮](ui)或[换成一张贴图](resources)。
- 已有 C# 项目，按需要查 [UI 的命名空间与控件](ui-api)、[绘制方法](graphics-api)和[可选模块](extensions)。玩法与界面用 C#，资源清单用 JSON，着色器示例用 Slang。
- 要换设备，先查[平台与发布](platforms)。Beacon 共享项目以 `net10.0` 为目标。各入口有自己的目标框架、图形设备和工具链，例如浏览器用 WebAssembly，visionOS 入口用 .NET 11 NativeAOT。

有预览的课程可以反复点「重置演示」。控件下方的「交互记录」会保留最近五条由示例上报的消息。想把预览拆开来看，可以从 [GalleryApp](../GalleryApp.cs) 找到初始化和切页，再读 [预览实现](../GalleryDemos.Modules.cs)。
