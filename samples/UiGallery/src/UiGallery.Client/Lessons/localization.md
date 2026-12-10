## 先把显示文字移出代码

资源清单里给每种语言一条 `wind.localization`。源文件是 UTF-8 文本，方括号中是键名：

```text
[TITLE]
信标已就绪
[HELP]
按下按钮，发送信号。
```

构建并挂载资源后，用 `SetCulture("zh-CN", assets.Chinese.Id, assets.English.Id)` 设置表的优先顺序。通过 `Translate("HELP")` 取字符串。语言切换时刷新现有控件，例如订阅 `Localization.Changed`，场景卸载时取消订阅。

<!-- code -->

试着选「日本語」。标题会换成日语，提示仍显示英文，因为日语表没有 `HELP`，程序接着在英文表里找。当所有表都没那个键时，页面会显示键名。用 `SetPreferredCulture` 可以按玩家偏好和地区规则自动选表。

<!-- preview -->

为长文字扩展容器，尽量用整句翻译。带数字或金额时检查布局和格式规则，发布时重点看裁剪后只剩半截的提示。

## 跟随系统语言并刷新现有界面

把项目有的语言表登记到字典。这里没有日语版时读英文，选中中文但单个键缺失时也继续查英文。

```csharp
var available = new Dictionary<string, ResourceId[]>
{
    ["zh-Hans"] = [assets.Chinese.Id],
    ["en"] = [assets.English.Id]
};

void RefreshLabels()
{
    title.Text = Localization.Translate("TITLE");
    scoreLabel.Text = string.Format(Localization.NumberFormat,
        Localization.Translate("SCORE"), score);
}

Localization.Changed += RefreshLabels;
SetLocalizationFromSystem(available, new LocalizationFallback(fallbackCultures: ["en"]));
RefreshLabels();
```

`SCORE` 在语言表里写成完整句子，例如「得分 {0:N0}」。退出时取消 `Changed` 订阅。让玩家指定语言时，可用 `SetPreferredCulture` 传入玩家首选和系统语言，不用另写一套回退查找。

[语言回退和地区字形](../../../../../docs/wiki/输入界面与本地化.md#localization)
