## 标签与富一点的文字

`UiLabelNode` 适合按钮旁边的说明和分行标签。用 `Wrapping`、`Trimming` 与对齐属性让它配合容器宽度。`UiTextNode` 可把文字当作独立节点，通过字体和节点几何安排其位置。

<!-- code: UiTextNode, UiLabelNode -->

`UiHyperlinkNode` 走控件的聚焦与激活路径。给 `Activated` 绑定目标，应用内导航和系统打开链接都由你决定。需要字形、竖排或 RTL 个性化排版时，先看底层文字布局，再选是否用控件封装。

<!-- code: UiHyperlinkNode, UiTextInputNode -->

下面可以试中英文、双向文本和跨字体排版。改变对齐或宽度，观察视觉排列与实际文字顺序。

[DrawingContext 文字绘制](graphics-text) · [本地化](localization)

<!-- preview -->
