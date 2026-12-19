# PS4 输入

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

比赛中左摇杆向上不会触发跳跃。切换菜单时先松开按键，让摇杆回中再继续操作。双人模式读取两只手柄。默认键盘映射只控制第一只。在 SDL 版中，F5 可加入下一位虚拟用户，F4 可退出最后一位。每位用户还需要独立按键绑定或自己的手柄。

## 其他按键

| PS4 手柄 | WindEngine | shadPS4 默认键盘 |
| --- | --- | --- |
| × / ○ / □ / △ | A / B / X / Y | N / B / V / C，或数字小键盘 2 / 6 / 4 / 8 |
| L1 / R1 | LeftShoulder / RightShoulder | Q / U |
| L2 / R2 | LeftTrigger / RightTrigger | E / O |
| L3 / R3 | LeftStick / RightStick 按下 | X / M |
| OPTIONS / 按下触摸板 | Start / Back | Enter / 空格 |
| 右摇杆上左下右 | RightStick | I / J / K / L |

两个摇杆均使用 X 向右、Y 向上的 `[-1, 1]` 范围，原始值 127 和 128 都映射到零。扳机保留 `[0, 1]` 范围的模拟量。按下触摸板映射到 Back，触点采样可以另外开启。

## 可选输入设备

- `Input.SetGamepadVibration(player, low, high, duration)` 接收 0 到 1 的低频大马达和高频小马达强度。每只手柄独立计时，单次最长 5 秒。后续调用替换当前指令，时长为零时停止。系统接管、暂停以及关闭手柄时停止振动。
- `PS4HostOptions.MapTouchpadToScreen` 将每只手柄的最多两个触点按控制器报告的触摸板尺寸映射到输出像素。引擎再换算为逻辑坐标。触点 ID 在不同手柄间互相独立，手柄离线或被系统接管时取消活动触点。
- `EnableKeyboard` 读取第一位登录用户的 HID 键盘，包括修饰键、方向键和编辑按键。文本按美式布局生成，支持 Shift、Caps Lock 和长按重复。Ctrl、Alt 及系统组合键抑制可打印文本。模拟器启动时加 `-Keyboard`。此模式会占用原本映射到手柄和快捷键的键盘输入。
- `EnableMouse` 读取合并鼠标的相对位移、五键及横纵滚轮。光标从画面中心开始并限制在输出范围内。同一帧内到达的按下与松开按顺序送入引擎。模拟器启动时加 `-Mouse`。
- `EnableSoftwareKeyboard` 启用手柄操作的系统对话框。未开启物理键盘时，文本输入开始便会打开对话框。编辑框仍有焦点时，按 OPTIONS 可重新打开。默认键位下 N 选择字符，O 提交，B 取消。对话框内的控制器输入不会触发游戏操作。提交产生一次整段替换，取消、终止或游戏文本已变时放弃本次编辑。上限为 2048 个 UTF-16 单元，较长文档和内嵌 NUL 不支持。模拟器[可能在日志中打印提交文本](https://github.com/shadps4-emu/shadPS4/blob/11557f2eb60b3b00712c8887c30852de7615d6df/src/core/libraries/ime/ime_dialog_ui.cpp#L1825)，安全字段必须用物理键盘。

## 已验证范围

- **模拟器已跑**。公开 shadPS4 0.21.0 Windows SDL 上，原生对照和同一份 C# PKG 从一位登录用户增加到两位、四位，再退回一位。四只虚拟手柄同时发出独立按键，第一和第三只同时上报触点。在 1080p 下，两处触点映射到逻辑 720p 的不同坐标。验证了[振动命令](https://github.com/shadps4-emu/shadPS4/blob/11557f2eb60b3b00712c8887c30852de7615d6df/src/core/libraries/pad/pad.cpp#L653-L666)返回、替换和定时停止。另有原生和 C# 的键盘、鼠标、系统输入法测试。详见 [PS4Host](../../../tests/PS4Host)。
- **模拟器内合成报告已跑**。覆盖按键掩码、摇杆端点和中心、扳机、系统拦截、同一手柄两指重排及取消、键盘重复和五键滚轮换算。未逐键进行实体输入测试。
- **真机未验证**。没有测试物理手柄、马达体感、硬件触摸板及 USB 键鼠。模拟器的[用户服务初始化](https://github.com/shadps4-emu/shadPS4/blob/11557f2eb60b3b00712c8887c30852de7615d6df/src/core/libraries/system/userservice.cpp#L1173-L1176)只返回成功。[scePadInit](https://github.com/shadps4-emu/shadPS4/blob/11557f2eb60b3b00712c8887c30852de7615d6df/src/core/libraries/pad/pad.cpp#L262-L266) 标为 `STUBBED`，会设置初始化标志。[打开和读取](https://github.com/shadps4-emu/shadPS4/blob/11557f2eb60b3b00712c8887c30852de7615d6df/src/core/libraries/pad/pad.cpp#L308-L473)使用模拟器内部的控制器状态。
