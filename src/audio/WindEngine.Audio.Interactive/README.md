# WindEngine.Audio.Interactive

游戏可以用一个事件名触发一组音效，把音量、音高、播放次序和混音关系放进资源包。播放器使用现有的 `AudioService`、资源租约和 PCM 输出设备。核心包仍可单独播放音效和音乐。

## 接入

下面的项目片段假设 `WindEngineVersion` 已设为项目使用的引擎版本。运行时支持 netstandard2.1、net8.0 和 net10.0。构建机使用 .NET 10 SDK。构建包自动向 windpack 注册编译器，游戏运行时只需要交互音频包。需要模块音乐时另行注册 [Tracker 解码器](../WindEngine.Audio.Tracker/README.md)。

```xml
<ItemGroup>
  <PackageReference Include="WindEngine.Audio.Interactive" Version="$(WindEngineVersion)" />
  <PackageReference Include="WindEngine.Build" Version="$(WindEngineVersion)" PrivateAssets="all" />
  <PackageReference Include="WindEngine.Audio.Interactive.Build" Version="$(WindEngineVersion)" PrivateAssets="all" />
  <WindResource Include="assets/pack.json" LogicalName="demo.catalog" />
</ItemGroup>
```

在 `assets/pack.json` 声明资源。事件表里的声音和曲目使用同一包的资源 ID，编译器会记录依赖。

```json
{
  "package": "demo",
  "namespace": "Demo",
  "class": "Content",
  "resources": [
    { "id": "Click", "group": "ui", "type": "wind.sound", "source": "click.wav" },
    { "id": "Motor", "group": "game", "type": "wind.sound", "source": "motor.ogg" },
    { "id": "Theme", "group": "music", "type": "wind.music", "source": "theme.ogg" },
    { "id": "Bank", "group": "game", "type": "wind.audioBank", "source": "bank.json" }
  ]
}
```

在 `assets/bank.json` 配置点击音冷却、循环声和暂停菜单的混音。

```json
{
  "version": 1,
  "buses": { "FX.Scene": 0, "Music": -3 },
  "snapshots": { "Pause": { "FX.Scene": -12, "Music": -6 } },
  "parameters": { "Speed": 0 },
  "tracks": { "Menu": "Theme" },
  "events": {
    "UI.Click": {
      "bus": "FX.UI",
      "cooldownMs": 50,
      "play": { "sound": "Click", "pitchSemitones": [-0.5, 0.5] }
    },
    "Engine": {
      "bus": "FX.Scene",
      "overflow": "shared",
      "play": {
        "sound": "Motor",
        "loopCount": 0,
        "curves": [
          { "parameter": "Speed", "property": "pitchCents", "points": [[0, 0], [100, 700]] }
        ]
      }
    }
  }
}
```

应用初始化时注册一次加载器。下例中的 `app` 是具备音频设备的 `Application`，播放器和对象随场景持有。

```csharp
using WindEngine.Audio.Interactive;
using WindEngine.Resources;

app.Resources.Register(new AudioBankLoader());
app.Resources.MountAssetCatalog("demo", "demo.catalog");
var content = new Demo.Content(app.Resources);
var player = await app.Audio!.LoadBankAsync(content.Bank);
var car = player.CreateObject();
var motor = car.Post("Engine");
player.PlayMusic("Menu");

// 游戏事件和每帧变化
player.Post("UI.Click");
car.SetParameter("Speed", 80, TimeSpan.FromMilliseconds(250));
var pauseMix = player.PushSnapshot("Pause");
// 退出暂停菜单
pauseMix.Dispose();

// 离开场景
motor?.Dispose();
car.Dispose();
player.Dispose();
app.Resources.Unmount("demo");
```

`LoadBank` 同步加载，`LoadBankAsync` 使用资源调度器，可传优先级和取消令牌。每个播放器持有一份租约，加载时会取得整个音频包的依赖。建议按常驻、场景和关卡分包。多个播放器共享音效 PCM，各自维护参数、播放位置和实例限制。释放播放器后再卸载资源包。

`Application` 每帧自动更新播放器。自行托管时，注册 `SoundResourceLoader`、`MusicResourceLoader`、`BinaryResourceLoader` 和 `AudioBankLoader`，每帧调用一次 `audio.Update(elapsed)`。无参 `Update()` 传入零时长，延时动作和按时间变化的参数需要实际帧时长。所有控制操作和资源释放均在资源所属线程执行。

## 事件表

| 字段 | 行为 |
| --- | --- |
| `play` | 默认节点是 `sound`。可设 `volumeDb`、`pitchSemitones` 范围、`pan`（−1 到 1）、`lowPass` 和 `highPass`（0 到 100）。`loopCount` 默认为 1，0 表示无限循环。 |
| `type` 与 `items` | `random` 按子项的 `weight` 抽取，`avoidRepeat` 控制近期排除数量。`sequence` 逐项选择。`continuous` 允许容器连续播放。`layer` 和 `blend` 同时播放子项，后者也用各层的参数曲线控制增益。`silent` 用 `durationMs` 表示静音时长。 |
| `type: switch` | 设置 `group`、`cases` 和 `default`。例如在 `Footstep` 中定义 `Surface` 分支，调用 `car.SetSwitch("Surface", "Gravel")` 只改变该对象。加上 `state: true` 后读取播放器的 `SetState`。 |
| `curves` | `parameter` 绑定参数名，`points` 是输入值递增的坐标对，`property` 支持 `volumeDb`、`pitchCents`、`pan`、`lowPass`、`highPass`。对象参数覆盖播放器参数，`ResetParameter` 可恢复继承。 |
| `actions` | 在可选的 `play` 后按序执行。可用 `kind` 指定 `play`、`event`、`trigger`、`switch`、`state`、`setParameter`、`setVolume`、`pause`、`resume`、`stop` 等。用 `delayMs` 延时，用 `transitionMs` 控制支持过渡的动作。播放控制的 `target` 引用具有顶层 `play` 的事件名，也可以用 `bus` 指定总线。 |
| `bus`、`duckBus`、`duckDb` | 点号分隔总线层级。可用 `SetBusVolume` 调节增益。`PushSnapshot` 可叠加，每份快照独立释放。多个事件同时压低同一总线时取最大衰减。 |
| `priority`、`cooldownMs`、`maxInstances`、`maxPerObject` | 数值越大的事件优先级越高，冷却按事件和对象计算。超过实例上限时，`overflow` 可选 `reject`、`oldest`、`restart`（替换最早实例）、`quietest`（按实例和距离增益比较）、`lowestPriority` 或 `shared`。 |

`Post` 返回实例句柄，找不到事件或请求被拒绝时返回 `null`。一次性音效自然播放完毕后回收。可以用句柄暂停、恢复、调音量或调用 `Stop(TimeSpan)` 淡出。`shared` 会复用同一对象上同一事件的实例，每次请求各持一个句柄，最后一个句柄释放时停止。对象释放会一并取消其播放和待执行动作。用 `SetSpatial` 更新监听者和发声者可控制距离衰减、声像与多普勒音高。

`EventLimit` 默认每个播放器 64 个同时活动的事件，包含延时事件。分层事件可能发出多路声音。核心 `SoundInstance.Priority` 单独用于可复用音效实例的声道分配，只有优先级严格更高的请求能抢占允许自动释放的实例。`Statistics` 提供当前对象、事件、延时动作、音效图和音乐程序的数量，以及累计拒绝和抢占次数。

## 音乐与已有事件表

普通背景音乐在 `tracks` 中声明。`PlayMusic` 重复请求相同曲目和循环方式会保留进度，`StopMusic(TimeSpan)` 可淡出。命名曲目使用 `Music` 总线的音量和静音设置。`CurrentTrack` 由播放器管理，可用于定位和读取 Tracker 行号。

需要按节拍切换、前奏与尾奏、过渡段或同步插入短乐句时，编译器还接受带 `nodes` 的版本 1 数字事件表。音乐片段使用 `musicSegment` 和 `musicTrack`，可通过 `musicPlaylist`、`musicSwitch`、过渡规则和 `Trigger` 组织。在资源包中，`media` 的值为资源 ID。音乐片段使用 `wind.binary` 中的 WAV 或 Ogg 数据，普通短音效用 `wind.sound`。可运行示例见 [MusicClock](../../../tests/WindEngine.Tests/InteractiveAudio/AudioBankTests.cs) 和[过渡测试](../../../tests/WindEngine.Tests/InteractiveAudio/MusicEntryChecks.cs)。

在 `Post` 前订阅 `Notification`，在更新阶段接收开始、停止、抢占、完成以及音乐的入口、标记、节拍和小节通知。音乐通知的 `Frame` 是该音乐程序的混音采样帧位置，输出设备还可能有缓冲延时。普通 `wind.music` 曲目的播放进度通过 `CurrentTrack.Position` 读取。

已有独立数字事件表和相对媒体路径时，可调用 `AudioEventPlayer.Load(resources, open, manifestPath, musicDevice: device)`。这个入口按需打开 WAV 和 Ogg，调用方持有播放器并负责每帧调用 `player.Update(elapsed)`。迁移到资源包时，将路径映射为资源 ID，再通过 `AudioService.LoadBank` 接管生命周期。运行时不依赖 Wwise 或 FMOD，也不直接读取它们的工程或原生音频包。
