## 先确认 `y` 的含义

`DrawString`、`DrawStringF`、`DrawStringColor` 和 `DrawTextFragment` 以基线为 `y`。矩阵版 `DrawStringMatrix` 把基线左端放在矩阵原点。用 `SetFont` 准备字体，颜色由 `SetColor` 提供，也可以直接传给矩阵版。

<!-- graphics: DrawString, DrawStringF, DrawStringMatrix -->

需要把一行字放在距上边 12 的位置时，可以先用 `12 + font.GetAscent()` 估算基线位置。多行按 `GetLineSpacing()` 推进。若把 12 直接当作基线，大号字的上半部分可能被裁掉。

## 测量和绘制复用同一份布局

先用 `Font.LayoutText` 排一段，再用 `DrawText(TextLayout, x, y)` 从布局左上绘制。改变宽度观察换行。竖排用 `TrueTypeFont.LayoutVerticalText` 和对应的 `DrawText` 重载，列高改变时，文字会重新分列。需要自己安排一行里的片段时，用 `DrawTextFragment` 提交已有片段及其偏移。

<!-- graphics: DrawText · 横排, DrawText · 竖排, DrawTextFragment -->

对于不变的说明文字，可以在内容、语言、字体或可用宽度改变时重新排版，其余帧复用布局。下面代码要导入 `WindEngine.Text`。先把宽度从 240 改成 120，比较省略号出现的位置。

```csharp
var layout = font.LayoutText("信标已就位，请选择下一站。",
    240, maxLines: 2, trimming: TextTrimming.Ellipsis);
g.DrawText(layout, 16, 12);
```

## 颜色标记与换行测量

`WriteString` 可设置对齐、选取原文片段和只测量的 `drawString: false`。`DrawStringColor` 写一行带 `^RRGGBB^` 和 `^oldclr^` 标记的文字。`WriteWordWrapped` 接受矩形，`DrawStringWordWrapped` 从基线开始。二者都支持宽度与行距。绘制前要留空间时，先调用 `GetWordWrappedHeight`，按需通过 `ref` 参数取得最大行宽等测量数据。

<!-- graphics: WriteString, DrawStringColor, WriteWordWrapped, DrawStringWordWrapped, GetWordWrappedHeight -->

最后一个预览先测量高度，再按这个高度画框和文本。若最后一行溢出，检查测量与绘制之间有没有换字体、改变行距或额外扣除内边距。希望可用宽度为 200、左右各留 10 时，先让外框宽 220。

示例用 `frame.Font` 和 `frame.SmallFont` 区分正文与测量标签。UI 需要自动布局和文本输入时，继续读 [文字控件](text) 与 [文本输入](editing)。
