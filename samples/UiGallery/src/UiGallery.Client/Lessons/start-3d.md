## 在同一个客户端加 3D 场景

先按 [2D 练习](start-2d) 跑通 `Beacon`。把 `FirstScene.cs` 放进 `src/Beacon.Client/`，跟 `FirstGame.cs` 放在一起。如果你复制了整个起步项目，这个文件已经在目录里。

`FirstScene` 初始化时把立方体顶点和索引上传给 `IStaticMeshDevice`，在逻辑更新中推进旋转角度，绘制时用世界、视图和投影矩阵提交网格。

<!-- code: src/Beacon.Client/FirstScene.cs -->

## 从现有入口启动 3D

用下面的代码更新 `platforms/Beacon.Windows/Program.cs`，让它根据 `--3d` 选择 App。复制了整个起步项目的话，这个入口已经写好了。同一个宿主继续负责窗口和事件，两个场景共用解决方案、包源和资源配置。

<!-- code: platforms/Beacon.Windows/Program.cs -->

```powershell
dotnet run --project platforms/Beacon.Windows -- --3d
```

## 改一下相机

打开 `FirstScene.Draw`，找到 `CreateLookAt`。把相机的 Y 从 `2.7f` 降到 `.8f`，再运行。现在更接近从正面看，能看到的方块顶面会变少。也可以把第二个方块的 Z 从 `-.48f` 改成 `1.25f`，观察谁挡住谁。

<!-- preview -->

每帧先清颜色和深度。提交顶点时，矩阵顺序是 `world * view * projection`。相机每帧从 `Render.ScreenWidth` 和 `Render.ScreenHeight` 算宽高比，拉伸窗口时画面也会跟着调整。

要用自己的模型，继续做 [glTF 与骨骼模型](models)。在那里需要手动引用 `WindEngine.Models` 和 `WindEngine.Models.Build`。
