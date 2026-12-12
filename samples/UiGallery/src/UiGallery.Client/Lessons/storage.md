## 给信标存个名字

预览写入的是 Gallery 自己的 `tutorial/beacon-name.txt`。保存后换一课再回来，名字会重新读出来。没有文件时，`UserData.Read` 返回 `null`。

<!-- preview -->

```csharp
Storage.UserData.Write("saves/name.txt", "Beacon"u8);
byte[] bytes = Storage.UserData.Read("saves/name.txt");
string name = bytes == null ? "" : System.Text.Encoding.UTF8.GetString(bytes);
```

游戏配置可以用 `Registry` 存布尔值和数值。稍复杂的存档格式留一个版本号，读取旧版本时走升级逻辑。浏览器和主机可能用虚拟存储，存档用宿主给的相对键名。

## 把结果送回应用线程

在 App 回调里用 `await` 避免阻塞。后台线程完成 I/O 后，通过 `app.Loop.InvokeAsync` 回到应用线程再更新节点或上传纹理。切场景时取消该场景的任务，退出时检查 `Loop.Lifetime`。从 App 调用 `.Result` 等应用线程的后续工作，可能把这个线程自己卡住。

文件选择和链接交给 `Interaction`。通知用 `Notifications`，在按钮等用户操作中请求权限。录音用 `Microphone.StartAsync()`，按 `SampleRate` 读 PCM16，离开录音页时 `Stop()`。支持情况和权限配置按宿主而定。

## 记住设置与存档版本

音量、窗口开关一类小值用 `Registry`。读取时给第一次运行准备默认值。提交设置窗口时用 `Flush`，如果宿主报告失败，可以把「保存失败」留在设置页上。

```csharp
double volume = Math.Clamp(Registry.GetDouble("audio.music") ?? .7, 0, 1);
Registry.SetDouble("audio.music", volume);
if (Audio != null) Audio.MusicVolume = volume;

bool saved = Registry.Flush();
```

关卡和分数适合写进同一个 `UserData` 文件，一次提交一个完整存档。存档头保留版本号，读取旧版本时再补字段或做转换。路径用 `saves/slot-1.bin` 这种相对名称，大小写要和写入时统一。内容缓存可以重新下载，存档和玩家设置要留在持久化位置。

[AppLoop 调度](../../../../../docs/应用循环.md) · [系统交互与存储](../../../../../docs/开发指南.md#存储与异步工作)
