## 给玩家替换信标贴图

只开放外观时，先试 [Pack Studio](../../../../../samples/PackStudio/Studio.md)。用 `WindEngine.ResourcePacks` 加载玩家资源包，制作工具独立运行。清单的 `userPacks` 声明游戏标识、资源 API 版本和允许覆盖的组。内部资源可以单独设置 `overridable: false`。

按[玩家资源包示例](../../../../../docs/wiki/玩家资源包.md)生成制作定义。先加载原图，再启用替换包并重新取得图片租约。确认关闭替换包后能回到原图，未开放的条目始终不受影响。运行时从游戏自带的定义确定开放范围。

## 让模组修改计分

运行[金币小游戏](../../../../../samples/Hello/examples/Hello.Mod.Game/README.md)，跟踪一次按键从原始计分到屏幕像素条的变化。游戏通过 `WindEngine.Mod` 定义 Hook 与允许调用的 API。玩法项目用 `WindEngine.Mod.Build` 生成绑定，宿主按需选择 Lua、JavaScript 或 .NET 后端。

先只启用一个模组，记录一次得分。再启用第二个，交换调用顺序。加法和乘法的顺序会改变结果。热换模组后，用同一输入重测，并验证卸载后的原始规则。

[Hook 声明与会话](../../../../../docs/wiki/玩家模组.md) · [托管模组兼容性](../../../../../docs/wiki/托管模组兼容性.md)

## 更新已发布的玩法

维护自己的玩法时，`WindEngine.Hotfix.ILRuntime` 需要在首包构建时标记入口并插桩。保留与首包匹配的产物，再生成补丁。配套素材可与补丁放入同一版 catalog。

在仓库根目录准备好 Windows NativeAOT 环境后，运行[热更新验证](../../../../../samples/Hello/examples/Hello.Hotfix/verify.ps1)。

```powershell
./build/pack-local.ps1 -Platforms @() -IncludeHotfixILRuntime
pwsh ./samples/Hello/examples/Hello.Hotfix/verify.ps1
```

核对首包场景的 39 + 1 和更新场景的 50 + 3。基础分来自资源，奖励变化来自方法补丁。把两项分别核对，才能识别只更新了一半的情况。

[官方更新流程](../../../../../docs/wiki/热更新.md) · [资源交付](resource-delivery)
