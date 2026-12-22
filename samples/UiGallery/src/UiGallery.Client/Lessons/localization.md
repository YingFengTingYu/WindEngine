## 先把显示文字移出代码

资源清单用一条 `wind.localization` 声明 `Messages`，默认文件是英文，中文与日文文件放在 `variants` 里。源文件是 UTF-8 文本，方括号中是键名。

```text
[TITLE]
信标已就绪
[HELP]
按下按钮，发送信号。
```

给 [Beacon 清单](resources) 的 `resources` 数组加入语言记录。例如 `{ "id": "Chinese", "type": "wind.localization", "source": "zh.txt", "group": "text" }`。再照样加入 `English` 和 `Japanese`，对应 `en.txt`、`ja.txt`。可以直接用 Gallery 自带的 [中文](../../../assets/zh.txt)、[英文](../../../assets/en.txt) 和 [日文](../../../assets/ja.txt) 三份表。

构建并挂载资源后，用 `SetCulture("zh-CN", assets.Messages.Id)` 同时切换文字和图片。其中 `assets` 是生成的访问类实例，例如 `new BeaconResources(Resources)`。通过 `Localization.Translate("HELP")` 取字符串。语言切换时刷新现有控件，例如订阅 `Localization.Changed`，场景卸载时取消订阅。

<!-- code -->

试着选「日本語」。标题会换成日语，提示仍显示英文，因为日语表没有 `HELP`，程序接着在英文表里找。当所有表都没那个键时，页面会显示键名。用 `SetPreferredCulture` 可以按玩家偏好和地区规则自动选表。

<!-- preview -->

## 让图标跟随语言

这个示例给 `Badge` 声明了两条 `variants` 规则。选择简体中文时，`zh-CN` 命中 `zh-Hans` 的心形图标。切到日语会换成蓝色图标，英语使用默认星形。界面只需保留 `assets.Badge.Bind()` 返回的句柄，每次切换后把句柄的 `Value` 赋给图片控件。图标下方显示实际命中的语言、倍率、回退原因、保留的原始数据量和纹理显存估算值。完整配置见 [Gallery 清单](../../../assets/gallery.pack.json)。

## 区分两个层次的回退

- **选哪种语言** 由偏好列表和可用语言决定。只提供英语时，未命中的日语偏好可以退到英语。`SetPreferredCulture` 若一个候选也未匹配，会返回 `false` 并保留原状态。
- **某一句读哪张表** 取决于有序的表。日语标题已命中时就不会被英文覆盖，缺失的 HELP 仍会继续查下一张表。给 `ja.txt` 补上 `[HELP]` 和下一行日文，重新构建，只有这句的回退结果应改变。

为长文字扩展容器，尽量用整句翻译。带数字或金额时检查布局和格式规则，发布时重点看裁剪后只剩半截的提示。

## 跟随系统语言并刷新现有界面

把项目有的语言表登记到字典。这里没有日语版时读英文，选中中文但单个键缺失时也继续查英文。

```csharp
var available = new Dictionary<string, ResourceId[]>
{
    ["zh-Hans"] = [assets.Messages.Id],
    ["en"] = [assets.Messages.Id]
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

示例表只带标题和提示。要试分数，请在英文回退表和中文表各加 `[SCORE]`，下一行写完整句子，例如「得分 {0:N0}」。切页时用 `Localization.Changed -= RefreshLabels;` 解除订阅。让玩家指定语言时，可用 `SetPreferredCulture` 传入玩家首选和系统语言，不用另写一套回退查找。

[语言回退和地区字形](../../../../../docs/wiki/输入界面与本地化.md#localization)
