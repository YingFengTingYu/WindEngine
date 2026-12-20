## 窗口变化和前后台

改变窗口大小，比较绘制像素和逻辑画面。点「视口实验」可以单独调节宽高比。预览只查询宿主公开的能力，不会启动录音或发送通知。

<!-- preview -->

入口项目负责窗口描述、后端、宿主输入与发布信息。游戏里用 `OnResize` 读取最新尺寸，重新排布 HUD，按需重建离屏目标。屏幕缩放或留黑时先确认逻辑画面、drawable 像素和 UI 安全区各自的范围。

例如窗口从 960 × 540 调整到 1440 × 810，逻辑区域可以保持原大小，窗口像素和离屏目标却可能各不相同。`OnResize` 可能早于初始化，手工排版先检查节点是否存在。安全区单独变化时处理 `OnSafeAreaChanged`。可以把两条路径都接到同一个排版方法，参考 [GalleryApp](../GalleryApp.cs)。

用 `OnActiveChanged` 处理暂停和回到前台。失焦时清理持续输入，打开暂停菜单时决定音乐和玩法时间怎么走。后台异步完成后还要检查场景是否已经退出。

## 需要系统帮忙的操作

`Application.Interaction` 提供文件选择、导出和打开外部链接。`OpenUrlAsync` 接收绝对 HTTP 或 HTTPS 地址，返回 `false` 时提示用户链接未能打开。文本编辑里的剪贴板操作由宿主文本输入服务处理，可以参考 [Gallery 的复制按钮](../GalleryView.cs)。

`Notifications` 负责宿主通知。只在相关功能被启用时请求权限。触屏设备与浏览器的权限、通知和音频行为可能不同，按实际宿主测试。

### 从玩家选的文件导入关卡

按钮调用 `PickFileAsync`。玩家取消时返回 `null`，宿主缺少文件选择能力时可能抛出 `PlatformNotSupportedException`。一次只能打开一个文件对话框，等待期间先禁用按钮，在 `finally` 中恢复。使用返回的流读取内容，处理完就释放。导出时用 `SaveFileAsync` 给一个建议文件名并等待玩家决定保存位置。

```csharp
var picked = await Interaction.PickFileAsync();
if (picked is null)
    return;

using var source = picked.Content;
await ImportLevelAsync(picked.Name, source);
```

导出时传入纯文件名，例如 `level.json`。`SaveFileAsync` 从流的当前位置开始读取，因此向 `MemoryStream` 写好内容后要先把 `Position` 设回 0。返回 `false` 表示取消，源流由调用方关闭。读取格式错误的关卡时，先保留当前关卡，验证完新数据再切换。

### 更新一组提醒

通知类型来自 `WindEngine.App.Services`。先看 `Notifications.Delivery`。`Unavailable` 表示不可用，`WhileRunning` 只能在程序运行期间投递，`SystemScheduled` 支持系统调度。`ScheduledBadge` 适用于角标提醒，界面文案要与宿主能力相符。从「启用提醒」按钮调用 `RequestPermissionAsync`。`ReplaceAsync` 接收完整提醒列表，因此修改一条时也要附上仍需保留的其他提醒。想清空提醒就传空列表。

```csharp
if (Notifications.Delivery != NotificationDelivery.Unavailable
    && await Notifications.RequestPermissionAsync())
{
    var reminder = new LocalNotification("beacon-ready", DateTimeOffset.Now.AddMinutes(5),
        "信标准备好了", "返回基地领取补给", "base");
    bool accepted = await Notifications.ReplaceAsync([reminder]);
    if (!accepted) Console.WriteLine("提醒没有保存");
}
```

每条提醒都要有唯一 ID，标题和正文不能为空。用户拒绝时保留游戏内提示。应用启动、恢复活动或更新时用 `TryTakeActivation(out var payload)` 取回打开通知时的参数，再按游戏支持的页面跳转。

[存档与设置](storage) · [各平台入口和发布](platforms)
