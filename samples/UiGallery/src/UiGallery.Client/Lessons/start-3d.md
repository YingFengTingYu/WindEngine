## 在同一个客户端加 3D 场景

先按 [2D 练习](start-2d) 跑通 `Beacon`。把 `FirstScene.cs` 放进 `src/Beacon.Client/`，跟 `FirstGame.cs` 放在一起。如果你复制了整个起步项目，这个文件已经在目录里。

从 `Beacon` 根目录运行时，不传参数仍然启动 2D。这一课只增加一个应用类和一条入口分支，保留原来的 `FirstGame.cs`。需要的网格接口在 `WindEngine.Graphics.Rendering`，矩阵用 `System.Numerics.Matrix4x4`。

`FirstScene` 初始化时把立方体顶点和索引上传给 `IStaticMeshDevice`，在逻辑更新中推进旋转角度，绘制时用世界、视图和投影矩阵提交网格。

<!-- code: src/Beacon.Client/FirstScene.cs -->

## 从现有入口启动 3D

用下面的代码更新 `platforms/Beacon.Windows/Program.cs`，让它根据 `--3d` 选择运行 `FirstGame` 或 `FirstScene`。复制了整个起步项目的话，这个入口已经写好了。同一个宿主继续负责窗口和事件，两个场景共用解决方案、包源和资源配置。

<!-- code: platforms/Beacon.Windows/Program.cs -->

```powershell
dotnet run --project platforms/Beacon.Windows -- --3d
```

第一个 `--` 告诉 `dotnet run` 把后面的参数原样传给游戏。窗口中应出现一绿一橙两个方块。若仍是 2D，确认替换的是入口项目的 `Program.cs`，并重新构建。若 `StaticMeshDevices.Get` 抛出 `NotSupportedException`，当前驱动没有实现 `IStaticMeshDevice`。

## 读懂第一帧

1. `CreateCube` 创建 24 个顶点和 36 个索引。每个面有自己的法线和明暗，即使两个面共用一个空间位置，也要分别存顶点。
2. `OnUpdate` 每秒把角度增加约 1 弧度。两个物体复用同一份网格，分别用正负角度得到相反的旋转方向。
3. `OnDraw` 清颜色，`Draw` 清一次深度，随后提交两个物体。交换两次 `DrawMesh` 调用，前面的不透明表面仍应挡住后面。若在两次提交之间清深度，第二个物体会盖住第一个。

## 改一下相机

打开 `FirstScene.Draw`，找到 `CreateLookAt`。把相机的 Y 从 `2.7f` 降到 `.8f`，再运行。现在更接近从正面看，能看到的方块顶面会变少。也可以把第二个方块的 Z 从 `-.48f` 改成 `1.25f`，观察谁挡住谁。

<!-- preview -->

预览里的滑块和暂停按钮只控制预览时钟。独立窗口持续旋转。提交顶点时，矩阵顺序是 `world * view * projection`。相机每帧从 `Render.ScreenWidth` 和 `Render.ScreenHeight` 算宽高比，拉伸窗口时画面也会跟着调整。

继续练习[网格与深度](drawing-3d)只需核心包。导入自己的 [glTF 与骨骼模型](models) 时，再引用 `WindEngine.Models` 和 `WindEngine.Models.Build`。
