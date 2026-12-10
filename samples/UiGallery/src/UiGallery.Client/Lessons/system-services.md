## 窗口变化和前后台

入口项目负责窗口描述、后端、宿主输入与发布信息。游戏里用 `OnResize` 读取最新尺寸，重新排布 HUD，按需重建离屏目标。屏幕缩放或留黑时先确认逻辑画面、drawable 像素和 UI 安全区各自的范围。

用 `OnActiveChanged` 处理暂停和回到前台。失焦时清理持续输入，打开暂停菜单时决定音乐和玩法时间怎么走。后台异步完成后还要检查场景是否已经退出。

## 需要系统帮忙的操作

文件选择、链接与剪贴板取决于宿主。用 App 的 `Interaction` 处理此类操作。文件对话框关闭后区分选择成功和取消；打开 URL 时检查宿主返回值，应用内的帮助页则可以走自己的导航。

`Notifications` 负责宿主通知。只在相关功能被启用时请求权限。触屏设备与浏览器的权限、通知和音频行为可能不同，按实际宿主测试。

### 从玩家选的文件导入关卡

按钮调用 `PickFileAsync`。返回 `null` 表示关闭了选择框或宿主不提供该功能。使用返回的流读取内容，处理完就释放。导出时用 `SaveFileAsync` 给一个建议文件名并等待玩家决定保存位置。

```csharp
var picked = await Interaction.PickFileAsync();
if (picked is null)
    return;

using var source = picked.Content;
await ImportLevelAsync(picked.Name, source);
```

### 更新一组提醒

先通过 `Delivery` 查看宿主能否投递通知。从「启用提醒」按钮调用 `RequestPermissionAsync`。`ReplaceAsync` 接收完整提醒列表，因此修改一条时也要附上仍需保留的其他提醒。想清空提醒就传空列表。

```csharp
if (await Notifications.RequestPermissionAsync())
{
    var reminder = new LocalNotification("beacon-ready", DateTimeOffset.Now.AddMinutes(5),
        "信标准备好了", "返回基地领取补给", "base");
    await Notifications.ReplaceAsync([reminder]);
}
```

在 App 恢复活动或更新时用 `TryTakeActivation(out var payload)` 取回打开通知时的参数，再按游戏支持的页面跳转。

[存档与设置](storage) · [各平台入口和发布](platforms)
