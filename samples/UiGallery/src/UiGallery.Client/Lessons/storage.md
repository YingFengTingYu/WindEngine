## 给信标存个名字

在预览里输入「信标 A」，点「保存」。接着改成另一个名字，先别保存，直接点「读取」。编辑框应该恢复「信标 A」。再切换课程并回来，检查能否读到同一份数据。

<!-- preview -->

## 分清不存在、空内容和读取失败

预览使用 Gallery 自己的 `tutorial/beacon-name.txt`。游戏可以换成 `saves/name.txt`。`Storage.UserData` 由宿主提供，名称相对于游戏的存储区。浏览器也能提供虚拟存储，游戏不用拼接安装目录或系统盘路径。

```csharp
// 在保存按钮的回调里调用，name 是编辑框当前的文字
void SaveName(string name)
{
    byte[] bytes = System.Text.Encoding.UTF8.GetBytes(name);
    if (bytes.Length > 1024)
        throw new ArgumentException("名字超过 1024 字节");
    Storage.UserData.Write("saves/name.txt", bytes);
}

// 打开页面或点击读取时调用
string? ReadName()
{
    byte[]? bytes = Storage.UserData.Read("saves/name.txt");
    return bytes == null ? null : System.Text.Encoding.UTF8.GetString(bytes);
}
```

- 第一次运行没有文件，`ReadName()` 返回 `null`，此时可以显示默认名。
- 保存过空名字，读取返回空字符串。要禁止空名字，在提交前检查 `string.IsNullOrWhiteSpace`。
- 1024 字节是本例的限制。试试同样长度的中文与英文，记录里的字节数会不同。把校验结果显示在表单里。读写出现 I/O 错误时保留草稿，给出重试入口，避免用默认内容覆盖旧档。

## 音量用设置，关卡用存档

简单开关和数值放在 `Registry`。`GetDouble` 在没有设置时返回 `null`，下例首次运行用 70%。恢复时应用一次音量，之后由「应用」按钮保存修改。

```csharp
double volume = Math.Clamp(Registry.GetDouble("audio.music") ?? .7, 0, 1);
if (Audio != null) Audio.MusicVolume = volume;

// 提交设置时，slider 的范围是 0 到 100
volume = slider.Value / 100;
Registry.SetDouble("audio.music", volume);
if (Audio != null) Audio.MusicVolume = volume;
bool saved = Registry.Flush();
```

`Flush` 返回失败或写入抛错时，提示设置未保存。某些宿主每次 `SetDouble` 就会写入，拖动时可以只试听，松手或确认时再保存。

关卡号、分数和背包应作为同一份完整存档写进 `saves/slot-1.bin`。为内容加版本号。读取旧版时补齐新增字段，遇到未知新版本时保留原文件。可以重新下载的内容另放[内容缓存](resource-delivery)。

[异步保存与退出](async) · [导入导出文件](system-services)
