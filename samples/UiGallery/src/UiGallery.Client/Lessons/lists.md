## 同样是上下滚动，内容由谁管理

预览左侧有十个房间，中间有 2,000 条资源，右侧是带滚动条的记录区。选中一个房间，再把中间一列滚到很远的位置并选中一条记录。查看「交互记录」，确认编号和刚才点击的一致。

<!-- preview -->

## 短列表和可复用行

`UiListNode` 持有实际子项，适合固定的关卡菜单。`AddTextItem` 创建一项，`SelectionChanged` 报告索引。清空选择时索引可能为 −1，读取数组前先检查。

<!-- code: UiListNode -->

`UiVirtualListNode` 根据 `ItemHeight` 和可见范围复用按钮。例子中视口高 240、行高 36，只能同时看到约七行。滚动之后，原来代表「资源 0001」的按钮可能显示完全不同的记录。

<!-- code: UiVirtualListNode -->

1. 在绑定回调里按 `index` 写入文字、字体、颜色和可用性。比如 `row.Enabled = index % 3 != 0;` 同时处理了启用和禁用两种情况。
2. 在列表上订阅一次 `ItemActivated` 执行动作。若每次绑定都用 `+=` 给行增加回调，滚动后一次点击可能执行多次。`SelectionChanged` 更适合刷新右侧详情。
3. 行数不变、内容改变时调用 `RefreshItems()`。增删数据后重新 `SetItems` 提交数量。按稳定 ID 找回选中项，再用 `SelectIndex` 将它带入视口。

## 给普通内容加滚动条

表单或帮助内容高低不一时，用 `UiScrollViewNode` 包住纵向容器。下方 24 行每行高 32，合计 768，超过高 180 的视口。先确认能滚到最后一行，再把滚动条作为同级节点绑定到 `scroll`。

<!-- code: UiScrollViewNode, UiScrollbarNode -->

滚动条也跟着移走时，检查它是否误加进了滚动内容。完全滚不动时，比较 `ContentSize.Height` 和 `ViewportSize.Height`。内容高度被固定为视口高度时没有多余范围。可在 `ScrollChanged` 中根据这两个值更新滚动条显隐。

嵌套滚动时，内层滚到底后再向下滚一次，外层就会接着滚。滚到顶部或左右边界时规则相同。若希望滚轮停在内层边界，设置 `inner.ScrollChainingEnabled = false`。这个选项只影响滚轮，拖动中途不会切换滚动容器。

[树形与表格](data) · [容器布局](layout) · [UI 索引](ui-api)
