## 把关卡笔记做成一页可滚动的帮助

点击预览开头的「补给清单」，确认视口跳到表格。再拖选表格中的一个名字，按 Ctrl+C。这个页面有三种独立职责，滚动容器管可见范围，Markdown 节点排版，游戏决定点链接和读图片时做什么。

<!-- preview -->

## 先让长文可以滚动

导入 `WindEngine.UI.Scrolling` 和 `WindEngine.UI.Controls`。先用下面的短例子确认正文可见，再把文字换成长段落。给滚动容器一个确定的高度，让文档按可用宽度计算自己的内容高度。改变窗口宽度，段落应重新换行。

<!-- code: UiScrollViewNode -->

## 给文档加锚点和插图

下面的完整片段替换上面的短例子。`icon` 是已加载图片，尚未准备素材时可以先去掉 `ResolveImage` 那一行，观察替代文字。

<!-- code: UiMarkdownNode -->

- `LinkActivated` 拿到的是目标字符串。`#补给清单` 交给 `ScrollToHeading`。找不到标题时它返回 `false`，检查标题拼写以及链接和标题是否在同一个节点里。应用内页面 ID 可以交给自己的导航函数。
- `ResolveImage` 把 `map-icon` 映射到游戏里的图片。节点会缓存解析结果，异步加载结束后调用 `RefreshImages()` 让它重新查找。页面保留资源租约直到文档移除。
- `SelectedText` 可以读取选区。应用接管复制时配置 `CopyRequested`。触屏默认拖动滚动，开启 `SelectOnTouchDrag` 后拖动会选字，给长文保留其他滚动方式。

想知道教程怎样把代码框和预览放在正文之间，可以读 [GalleryView.Show](../GalleryView.cs)。[图片资源](resources) · [滚动容器](lists)
