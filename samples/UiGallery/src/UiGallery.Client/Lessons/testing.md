## 在不同更新频率下重放输入

预览直接调用 Beacon 的 `PlayerMotion.Move`，起点固定为 0.5。切换 30、60 和 120 Hz，核对四行结果。更新次数变了，同样长的移动时间应产生同样的位移。

<!-- preview -->

## 写一个不依赖窗口的回归检查

创建控制台测试项目，引用 `Beacon.Simulation`。把下面的循环放进入口，运行时无需创建图形或音频设备。

```csharp
using Beacon.Simulation;

foreach (int hz in new[] { 30, 60, 120 })
{
    double x = .5;
    for (int i = 0; i < hz / 2; i++)
        x = PlayerMotion.Move(x, 1, 1d / hz);
    if (Math.Abs(x - .775) > .000001)
        throw new InvalidOperationException($"hz={hz}, x={x}");
}
```

把步长故意固定为 `1d / 60` 试一次。30 Hz 只执行 15 步，角色就走不到目标位置。恢复后再加上松键、相反方向与边缘钳制检查。

## 分开测玩法和画面

在[调度器](game-loop)实验中输入 200 毫秒，记录更新次数和丢弃时间。再去[设备能力](device)看当前后端。固定输入的结果可以用数值断言。检查抗锯齿、裁剪或混合时，还需要在实际目标上绘制和回读像素。

[模拟层源码](../../../starter/src/Beacon.Simulation/PlayerMotion.cs) · [仓库测试项目](../../../../../docs/wiki/测试与示例.md)
