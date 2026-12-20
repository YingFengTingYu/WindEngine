# WindEngine 原生 Tizen TV 宿主

目标为 Samsung Tizen TV 10.0（`net8.0-tizen10.0`），使用 .NET 10 SDK 构建，运行时由电视提供 .NET 8。不是 Tizen 8.0，也不承诺覆盖旧款电视、手表或其他 Tizen 设备。TizenFX/NUI 管理窗口、应用生命周期和 GL 上下文；WindEngine 复用 .NET 8 版核心与 OpenGL 渲染器。仅使用设备系统的 EGL/GLES 入口和公开的托管平台 API，不打包或链接自建原生库，不引用 SDL、GLFW 或私有音频 C API。

```sh
dotnet build samples/Hello/platforms/Hello.Tizen -c Release
python3 tests/TizenSmoke/verify-tpk.py samples/Hello/platforms/Hello.Tizen/bin/Release/net8.0-tizen10.0/org.windengine.hello-0.1.0.tpk
```

源码工程不进入默认解决方案构建。TPK 使用 SDK 默认测试证书；在电视上安装前按 [Samsung SDK 指南](https://developer.samsung.com/smarttv/develop/tizen-net-tv/getting-started/setting-up-development-environment.html) 选择设备证书和 TV Extension 10.0。根据设备限制可在应用入口设 `PreferredGlesVersion = 2`。不复制 TizenFX/TV 参考程序集；真机缺少 TV GamePad API 时退回 NUI 数字按键。没有可用的系统 EGL/GLES 时记录错误并退出，不回退到自带驱动。

| 能力 | Tizen 实现与限制 |
| --- | --- |
| 窗口和绘制 | NUI 全屏 GLView，GLES 3／2，还原系统 drawable 尺寸和帧缓冲，支持引擎逻辑分辨率；可配 overscan、安全区。桌面窗口尺寸切换、多显示器、刷新率切换不暴露。 |
| 生命周期、数据、资源 | NUI 暂停／恢复和退出，游戏线程独立；系统语言，`Tizen.Applications.Preference` 游戏设置，应用数据目录、缓存和只读 `res/wind-assets`；同一份资源不重复打包。 |
| 输入 | 遥控方向键、确认与返回，键盘、鼠标、滚轮和 NUI 报告的触控；保留系统指针或使用软件光标。手柄使用 Samsung TV 托管接口，最多四个槽，双摇杆、扳机、D-pad、按键、连接状态和能力查询；震动按设备能力可用。保留 NUI 数字输入作为无 TV API 时的降级。 |
| 软键盘和剪贴板 | NUI 文本控件与系统 IME，维护选择区和 UTF-16 光标；异步纯文本剪贴板。电视固件可限制剪贴板。 |
| 声音 | TizenFX AudioPlayback 播放 48 kHz PCM，音效和流式音乐沿用核心混音，路由交给系统。应用自行启用麦克风并申明 `http://tizen.org/privilege/recorder`；需要可用设备和权限。 |
| 系统操作 | 用 AppControl 请求系统浏览器和文件选择器；系统无处理应用、只能返回非文件 URI 时明确失败。错误弹窗由 NUI 显示。没有通用系统另存为接口。 |
| 通知与读屏 | 可选进程存活时的 TizenFX 通知，需要 `http://tizen.org/privilege/notification` 及固件支持；不在退出后新发通知。可显式启用已送达通知的实验性点击重开（见下文）。可用时用 NUI 默认语音朗读，不声称自定义语音列表或完整系统读屏节点桥接。 |
| 未接 | 无公开合适接口或未完成验证的传感器、系统视频、退出后通知及多屏等未声明支持。视频可以按游戏需求从引擎的可选后端另行接入。 |

验证分层：使用 Samsung SDK 编译并审计实际 TPK；Linux `tests/TizenSmoke` 使用相同 GLES 加载器和 Hello 应用真实读回颜色、字体像素，分别验证 GLES 2 和 3。Linux 不是三星电视，不能代替对 NUI、遥控器、游戏手柄、音频、权限和应用签名的实机检查。

### 实验：点击已送达的通知重开

同时设置 `TizenHostOptions.EnableNotifications = true` 和
`EnableExperimentalNotificationRelaunch = true`。通知上附带指向自身应用 ID 的
`AppControl`，不调用外部应用。应用私有数据中最多保留 64 条、每条 16 KiB、
七天有效的一次性点击参数；点击前若无法保存，则保留普通通知。
游戏通过 `SystemNotifications.TryTakeActivation` 领取参数，冷启动也一样。
该选项不提供后台调度，`Delivery` 仍是 `WhileRunning`。

此路径需真机验证。应在 TV 上分别测试运行中点击、通知送达后完全退出再点击、
默认关闭时不重开，以及固件拒绝设置通知动作时仍能显示普通通知。
