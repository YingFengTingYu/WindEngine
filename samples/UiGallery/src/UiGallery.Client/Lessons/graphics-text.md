## 先确认 `y` 的含义

`DrawString`、`DrawStringF`、`DrawStringColor` 和 `DrawTextFragment` 以基线为 `y`。矩阵版 `DrawStringMatrix` 把基线左端放在矩阵原点。用 `SetFont` 准备字体，颜色由 `SetColor` 提供，也可以直接传给矩阵版。

<!-- graphics: DrawString, DrawStringF, DrawStringMatrix -->

先用 `Font.LayoutText` 排一段，再用 `DrawText(TextLayout, x, y)` 从布局左上绘制。改变宽度观察换行。竖排用 `TrueTypeFont.LayoutVerticalText` 和对应的 `DrawText` 重载，列高改变时，文字会重新分列。需要自己安排一行里的片段时，用 `DrawTextFragment` 提交已有片段及其偏移。

<!-- graphics: DrawText · 横排, DrawText · 竖排, DrawTextFragment -->

## 彩色旧式文本和测量

`WriteString` 可设置对齐、选取原文片段和只测量的 `drawString: false`。`DrawStringColor` 写一行带 `^RRGGBB^` 和 `^oldclr^` 标记的文字。`WriteWordWrapped` 接受矩形，`DrawStringWordWrapped` 从基线开始；二者都支持宽度与行距。绘制前要留空间时，先调用 `GetWordWrappedHeight`，按需通过 `ref` 参数取得最大行宽等测量数据。

<!-- graphics: WriteString, DrawStringColor, WriteWordWrapped, DrawStringWordWrapped, GetWordWrappedHeight -->

示例用 `frame.Font` 和 `frame.SmallFont` 区分正文与测量标签。UI 需要自动布局和文本输入时，继续读 [文字控件](text) 与 [文本输入](editing)。
