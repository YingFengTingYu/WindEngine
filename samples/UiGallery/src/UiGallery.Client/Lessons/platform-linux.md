## 先确认图形会话

Linux 原生宿主直接连接系统的 X11 或 Wayland。要沿用跨平台的 SDL2 窗口，按 [SDL2 入口](platform-sdl2) 操作。这一课使用 `WindEngine.Platforms.Linux`。

先在有桌面会话的 Linux 机器上，从 **WindEngine 仓库根目录** 运行对应的 Hello 示例。第一条用 X11，第二条显式选择 Wayland。关闭窗口后再试另一条。

```sh
dotnet run --project samples/Hello/platforms/Hello.Linux -f net10.0
dotnet run --project samples/Hello/platforms/Hello.Linux -f net10.0 -- --wayland
```

X11 需要可用的 `DISPLAY`，也可以经 XWayland 运行。原生 Wayland 需要 xdg-shell 和 Wayland 客户端库。OpenGL 路径还要有可用的 EGL 驱动，Vulkan 路径需要加载器和对应窗口系统的 surface 扩展。宿主不会自动在两套窗口系统之间切换。

## 加一个 Beacon.Linux 项目

用 PowerShell 在仓库根目录执行 `./build/pack-local.ps1 -Platforms @('Linux')`，或从包源取同版包。在 [Beacon](start-2d) 目录下保存两个文件。尚未安装 Windows 工具链时，可以直接构建 Linux 入口，它会带上共享项目。

<!-- code: platforms/Beacon.Linux/Beacon.Linux.csproj, platforms/Beacon.Linux/Program.cs -->

在 **Beacon 根目录** 运行，按实际桌面会话决定是否传 `--wayland`。

```sh
dotnet sln Beacon.slnx add platforms/Beacon.Linux/Beacon.Linux.csproj
dotnet run --project platforms/Beacon.Linux -- --wayland
dotnet publish platforms/Beacon.Linux -c Release -o dist/beacon-linux
```

这个发布命令生成依赖运行时的目录。复制整个目录到安装了 .NET 10 的 Linux 桌面，再从目录中运行 `dotnet Beacon.Linux.dll --wayland`。X11 下省略最后一个参数。

## 窗口出现后再调后端

`GraphicsBackend.Auto` 会先试可用的已保存偏好，再尝试 GLES、桌面 GL 和 Vulkan。显式指定后端有助于复现初始化失败。窗口能打开后，检查方向键、改变尺寸和失焦时的行为，再看 `wind-assets` 中是否带上 `beacon.catalog`。

在宿主线程调用 `LinuxHost.GetDisplays()` 查看当前输出。下次启动可以用 `StartFullScreen` 配合 `StartupDisplayName` 请求指定屏幕。输出名可能随会话变化，Wayland 下最终位置由合成器决定。

[原生库、音频、输入法与全屏](../../../../../src/platforms/WindEngine.Platforms.Linux/README.md) · [回到平台选择](platforms)
