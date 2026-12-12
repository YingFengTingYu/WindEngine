## 从一棵节点树开始

从 dev.71 起，本例使用 `WindEngine.UI.Containers`、`WindEngine.UI.Controls` 和 `WindEngine.UI.Layout`。直接创建根节点时还要导入 `WindEngine.UI.Core`。

在 `UI.ScreenRoot.RootNode` 下加 `UiSafeAreaNode`，再放面板和按钮。预览里的三个节点放在 `UiStackPanelNode` 中，窗口变宽时，按钮会跟着容器变宽。

固定在角落的控件用 `UiLayoutSpec.TopRight` 之类的锚点。设置菜单通常需要 `UiScrollViewNode`，分辨率低时仍然能滚到下面。输入框、弹出菜单和对话框可以直接用已有控件。

图标按钮如果没有文字，给 `AccessibleName` 填用户能理解的操作名，例如「返回」或「播放」。试一下下面的按钮，鼠标和确认键走同一个 `Activated` 回调。发布到电视或掌机前，用手柄从第一页开始走一遍焦点和返回流程。

<!-- preview -->
<!-- code -->

`Fonts.Create(size)` 会使用引擎的字库。要导入自己的字体，可以声明 `wind.font` 或 `wind.fontStyle`。要加系统焦点朗读，先看 `Speech.IsAvailable()`，从已安装音色里选一个再启用 `Narration`。

### 控件练习

[按钮与选择](buttons) · [文本与数值输入](editing) · [下拉选择](choices) · [列表与树](lists) · [数据控件](data) · [容器布局](layout) · [对话框和菜单](overlays) · [导航与标签页](tabs) · [状态反馈](feedback) · [文字](text) · [Markdown](markdown) · [图像与视频](media) · [拖放](drag)

[UI、字体和无障碍 API](../../../../../docs/wiki/输入界面与本地化.md)
