# PS4 手柄输入

WindEngine 通过 OpenOrbis 的 `SceUserService` 枚举已登录用户，再用 `ScePad` 读取每位用户的标准手柄。每帧最多读四个用户，设备 ID 使用用户 ID。手柄断开时对应槽位为空。系统接管按键时，输入源保留连接状态并清空按键、摇杆和扳机。

## 用 shadPS4 玩 Flipside

以 [shadPS4 0.21.0 默认键位](https://github.com/shadps4-emu/shadPS4/blob/11557f2eb60b3b00712c8887c30852de7615d6df/src/input/input_handler.cpp#L55-L107)为准。已有自定义键位时，以模拟器的配置为准。没有实体手柄时，这个版本会给第一位用户创建一个由键盘控制的虚拟手柄。

| 操作 | PS4 手柄 | shadPS4 默认键盘 |
| --- | --- | --- |
| 菜单移动 | 方向键或左摇杆 | 方向键或 W / A / S / D |
| 确认 | × | N 或数字小键盘 2 |
| 返回（菜单支持时） | ○ | B 或数字小键盘 6 |
| 比赛中左右行驶 | 方向键左右或左摇杆左右 | ← / → 或 A / D |
| 跳跃 | × 或方向键上 | N、数字小键盘 2 或 ↑ |
| 暂停和继续 | OPTIONS 或按下触摸板 | Enter 或空格 |

比赛中左摇杆向上不会触发跳跃。切换菜单时先松开按键，让摇杆回中再继续操作。双人模式读取两只手柄。默认键盘映射只控制第一只，第二位玩家需要另一只手柄和登录用户。

## 其他按键

| PS4 手柄 | WindEngine | shadPS4 默认键盘 |
| --- | --- | --- |
| × / ○ / □ / △ | A / B / X / Y | N / B / V / C，或数字小键盘 2 / 6 / 4 / 8 |
| L1 / R1 | LeftShoulder / RightShoulder | Q / U |
| L2 / R2 | LeftTrigger / RightTrigger | E / O |
| L3 / R3 | LeftStick / RightStick 按下 | X / M |
| OPTIONS / 按下触摸板 | Start / Back | Enter / 空格 |
| 右摇杆上左下右 | RightStick | I / J / K / L |

两个摇杆均使用 X 向右、Y 向上的 `[-1, 1]` 范围，原始值 127 和 128 都映射到零。扳机保留 `[0, 1]` 范围的模拟量。当前后端支持触摸板按下，不提供触摸坐标、体感、振动、鼠标、键盘或文本输入。

## 已验证范围

- **模拟器已跑**。使用公开 shadPS4 0.21.0 Windows SDL，在没有实体手柄的环境中，原生探针读取第一位用户的 8 份虚拟手柄报告，关闭后再读返回无效句柄。NativeAOT 探针使用 WindEngine 的 `IInputSource` 两次打开、读取、关闭，再验证设备类型和能力。
- **模拟器内合成报告已跑**。将按钮位、摇杆端点和中心、扳机、断开和系统拦截等已知输入写入与 OpenOrbis 一致的 120 字节报告，通过相同的 C# 解码函数检查结果。默认键位来自模拟器随附配置，未逐键进行实体输入测试。
- **真机未验证**。未实测实体手柄、热插拔、多人登录或完整游戏操作。模拟器的 [用户服务初始化和终止](https://github.com/shadps4-emu/shadPS4/blob/11557f2eb60b3b00712c8887c30852de7615d6df/src/core/libraries/system/userservice.cpp#L1173-L1176)只返回成功。日志会将 [scePadInit](https://github.com/shadps4-emu/shadPS4/blob/11557f2eb60b3b00712c8887c30852de7615d6df/src/core/libraries/pad/pad.cpp#L262-L266) 标成 `STUBBED`，该调用设置了打开手柄所需的初始化标记。[打开和读取](https://github.com/shadps4-emu/shadPS4/blob/11557f2eb60b3b00712c8887c30852de7615d6df/src/core/libraries/pad/pad.cpp#L308-L473)使用模拟器的控制器状态。
