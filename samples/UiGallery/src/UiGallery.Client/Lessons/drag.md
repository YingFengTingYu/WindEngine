## 把药剂从第一格移到第三格

先把治疗药剂拖到空槽，第一格应变空。再把它拖到能量晶体上，这次两个物品交换位置。点「重置演示」回到初始状态。也可以给第一格焦点，按确认键拾取，用方向键移动到第三格，再确认放下。

<!-- preview -->

## 先判断，放下时再修改

给同一 UI 根下的按钮设置 `DragDrop`。下面的简化片段只允许从源按钮移动到空目标。先创建两个按钮并分别命名为 `source`、`target`。第二个片段展示如何给单个槽位设置名称和载荷。

<!-- code -->

- `CreatePayload` 在拾取时产生载荷。空槽返回 `null`。这时先保留原物品，取消操作就无需回滚。
- `CanDrop` 可能在指针经过目标时反复执行，只检查载荷类型、源位置和目标是否接受。不要在这里扣减物品。
- `Dropped` 才提交修改。预览传递的是源索引，目标允许非空槽位，因而也能交换。键盘或手柄操作时可以依靠载荷和目标完成同一逻辑。

## 扩展到任意两个槽位

假设 `items` 是背包数组，`index` 是当前槽位的局部索引。每次循环用 `int index = i;` 固定回调对应的格子。`RefreshSlot` 根据数组刷新文字、颜色和可访问名称。

```csharp
slot.DragDrop = new UiDragDropBehavior
{
    CreatePayload = () => items[index].Length == 0 ? null : index,
    CanDrop = drop => drop.Payload is int source
        && (uint)source < items.Length && source != index
        && items[source].Length > 0,
    Dropped = drop =>
    {
        int source = (int)drop.Payload;
        (items[source], items[index]) = (items[index], items[source]);
        RefreshSlot(source);
        RefreshSlot(index);
    }
};
```

再试空槽拾取、放回原格和中途取消。三种操作都应保留原数据。若希望禁止交换，给 `CanDrop` 增加目标为空的判断。[预览源码](../GalleryDemos.Collections.cs) · [输入路由](input-routing)
