## 一个看得见的字，可能占几个位置

在「编辑字素」标签中，把光标放在 `A👩‍💻B` 的 B 之前，按一次退格。观察删掉的内容，再看「交互记录」里的 UTF-16 长度。用 `e` 加组合重音、旗帜和中文重复这一步。

<!-- preview -->

`string.Length` 统计 UTF-16 代码单元。上面的程序员图标由两个补充平面字符和一个连接符组成，占五个代码单元，编辑时却应作为一个字素。要给名字限制可见字数，可以用 `System.Globalization.StringInfo.ParseCombiningCharacters(text).Length`。存档或传输按字节限制时，另算 UTF-8 字节数。

## 标签、竖排与对齐

单独一行提示可以用 `UiTextNode`。需要换行、裁剪或竖排时选 `UiLabelNode`。给标签明确的宽度，再设置 `Wrapping` 和 `Trimming`。容器怎么摆放标签由 `Layout` 控制，文字在标签里怎么对齐由标签的对齐属性控制。

<!-- code: UiTextNode, UiLabelNode -->

`VerticalColumnOrder` 来自 `WindEngine.Text.Vertical`。观察预览中的两块竖排文字，两边都从上到下读，换列方向不同。双向文本则要保留原字符串顺序，尤其注意括号与数字。变体选择符可以请求文字或 Emoji 外观，实际字形取决于字体，默认字库使用黑白 Emoji。

## 让读者能操作文字

`UiHyperlinkNode` 的 `Activated` 可以切换游戏内页面，「编辑字素」里的链接就会打开 Markdown 阅读器。需要输入和选择时换成 `UiTextInputNode`。把组合字素复制、粘贴到行尾，检查方向键、退格和撤销能否恢复原文。

<!-- code: UiHyperlinkNode, UiTextInputNode -->

[绘制与测量文字](graphics-text) · [本地化](localization) · [字体与文字排版](../../../../../docs/字体与文字排版.md)
