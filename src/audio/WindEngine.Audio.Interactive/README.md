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
    { "id": "Theme", "group": "music", "type": "wind.audioStream", "source": "theme.ogg" },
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
  "parameterRanges": { "Speed": [0, 160] },
  "loading": { "Motor": "onDemand", "Theme": "streaming" },
  "busLimits": { "FX": 16 },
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

app.Resources.Register(new AudioBankLoader { PcmCacheBudgetBytes = 32L << 20 });
app.Resources.Register(new AudioStreamLoader());
app.Resources.MountAssetCatalog("demo", "demo.catalog");
var content = new Demo.Content(app.Resources);
var player = await app.Audio!.LoadBankAsync(content.Bank);
await player.PrepareMediaAsync("Motor");
var car = player.CreateObject();
var motor = car.Post(Demo.Content.BankEvents.Engine);
player.PlayMusic("Menu");

// 游戏事件和每帧变化
player.Post(Demo.Content.BankEvents.UI_Click);
car.SetParameter(Demo.Content.BankParameters.Speed, 80, TimeSpan.FromMilliseconds(250));
var pauseMix = player.PushSnapshot("Pause");
// 退出暂停菜单
pauseMix.Dispose();

// 离开场景
motor?.Dispose();
car.Dispose();
player.Dispose();
app.Resources.Unmount("demo");
```

资源 ID 为 `Bank` 时，构建器生成 `BankEvents` 和 `BankParameters`，成员分别为 `AudioEventId` 和 `AudioParameterId`。点、空格、短横线和斜线会转成下划线，重名时报错。动态配置仍可使用 `player.Post("UI.Click")` 等字符串调用。数字事件表按 `names` 中的别名生成事件 ID。

## 媒体加载与释放

`LoadBank` 同步加载，`LoadBankAsync` 使用资源调度器，可传优先级和取消令牌。每个播放器持有一份租约。`loading` 按资源 ID 选择策略，编译器为三种策略保留完整的依赖关系。

| 策略 | 适用资源 | 运行时行为 |
| --- | --- | --- |
| `resident`（默认） | 短音效、分层音乐片段、普通曲目 | 加载音频包时取得依赖。分层音乐保留编码数据，在准备片段时按输出采样率解码。 |
| `onDemand` | `wind.sound`、`wind.binary`、`wind.music` | 首次使用时同步加载。音效和分层音乐可提前调用 `PrepareMediaAsync`，曲目在 `PlayMusic` 时取得租约。 |
| `streaming` | `tracks` 引用的 `wind.audioStream` | 用 `AudioStreamLoader` 打开 Ogg Vorbis 或 MP3。每个播放器独立读取，在应用线程补充 16,384 帧的立体声环形缓冲。 |

预热操作需要应用循环，媒体读取接受优先级和取消令牌。相同加载器下的包共享按需解码的 PCM，默认缓存预算为 32 MiB。超出预算时优先淘汰最久未使用的条目。正在播放的声音保留对缓冲区的引用，实际占用可能高于缓存预算。常驻资源和流式缓冲分别统计。

对按需加载的分层音乐调用 `PrepareMediaAsync` 时，播放器会按输出采样率预解码文件头，并结合乐段入口、轨道起始时间和裁剪位置预读入口附近的音频。每份媒体每次最多准备 5 页，每页 8192 个采样帧，计入上述共享缓存。若多个状态可能在同一节拍前连续变化，可以提前准备各个候选乐段的入口媒体。预热不会选择播放分支或改变切换时间。

长曲目宜放入支持定位的未压缩资源束。若整项资源经资源束压缩，读取时仍可能驻留整份编码数据。应用线程停顿过长时，音频回调会留空缺失的帧，`StreamUnderruns` 随之增加。

调用 `Dispose()` 会立即停止播放。若希望尾音自然结束，可调用 `ReleaseWhenIdle()`，播放器会拒绝新播放，在现有事件和曲目结束后释放租约。循环声、循环曲目和暂停的实例需要主动停止或恢复。等播放器释放后再卸载资源包。

`Application` 每帧自动更新播放器。自行托管时，注册 `SoundResourceLoader`、`MusicResourceLoader`、`BinaryResourceLoader` 和 `AudioBankLoader`，每帧调用一次 `audio.Update(elapsed)`。无参 `Update()` 传入零时长，延时动作和按时间变化的参数需要实际帧时长。所有控制操作和资源释放均在资源所属线程执行。

## 事件表

| 字段 | 行为 |
| --- | --- |
| `play` | 默认节点是 `sound`。可设 `volumeDb`、`pitchSemitones` 范围、`pan`（−1 到 1）、`lowPass` 和 `highPass`（0 到 100）。`loopCount` 默认为 1，0 表示无限循环。 |
| `type` 与 `items` | `random` 按子项的 `weight` 抽取，`avoidRepeat` 控制近期排除数量。`sequence` 逐项选择。`continuous` 允许容器连续播放。`layer` 和 `blend` 同时播放子项，后者也用各层的参数曲线控制增益。`silent` 用 `durationMs` 表示静音时长。 |
| `type: switch` | 设置 `group`、`cases` 和 `default`。例如在 `Footstep` 中定义 `Surface` 分支，调用 `car.SetSwitch("Surface", "Gravel")` 只改变该对象。加上 `state: true` 后读取播放器的 `SetState`。 |
| `curves` | `parameter` 绑定参数名，`points` 是输入值递增的坐标对，`property` 支持 `volumeDb`、`pitchCents`、`pan`、`lowPass`、`highPass`。对象参数覆盖播放器参数，`ResetParameter` 可恢复继承。 |
| `actions` | 在可选的 `play` 后按序执行。可用 `kind` 指定 `play`、`event`、`trigger`、`switch`、`state`、`setParameter`、`setVolume`、`pause`、`resume`、`stop` 等。用 `delayMs` 延时，用 `transitionMs` 控制支持过渡的动作。播放控制的 `target` 引用具有顶层 `play` 的事件名，也可以用 `bus` 指定总线。 |
| `bus`、`duckBus`、`duckDb` | 点号分隔总线层级。`SetBusVolume` 调节增益，`SetBusHighPass` 控制高通，`SoloBus` 独听指定总线，传入 `null` 取消。`PushSnapshot` 可叠加，每份快照独立释放。多个事件同时压低同一总线时取最大衰减，`duckAttackMs` 和 `duckReleaseMs` 控制压低与恢复时间。 |
| `priority`、`cooldownMs`、`maxInstances`、`maxPerObject` | 数值越大的事件优先级越高，冷却按事件和对象计算。超过实例上限时，`overflow` 可选 `reject`、`oldest`、`restart`（替换最早实例）、`quietest`（按实例和距离增益比较）、`lowestPriority` 或 `shared`。 |

`Post` 返回实例句柄，找不到事件或请求被拒绝时返回 `null`。一次性音效自然播放完毕后回收。可以用句柄暂停、恢复、调音量或调用 `Stop(TimeSpan)` 淡出。`shared` 会复用同一对象上同一事件的实例，每次请求各持一个句柄，最后一个句柄释放时停止。对象释放会一并取消其播放和待执行动作。用 `SetSpatial` 更新监听者和发声者可控制距离衰减、声像与多普勒音高。

`EventLimit` 默认每个播放器 64 个同时活动的事件，包含延时事件。分层事件可能发出多路声音。核心 `SoundInstance.Priority` 单独用于可复用音效实例的声道分配，只有优先级严格更高的请求能抢占允许自动释放的实例。`Statistics` 提供当前对象、事件、延时动作、音效图和音乐程序的数量，以及累计拒绝和抢占次数。

对播放句柄调用 `SetParameter` 可单独改变这次播放的曲线输入，`ResetParameter` 恢复继承。顶层 `parameterRanges` 指定各参数的最小和最大值。对象可以用 `Follow` 传入监听者、声源和可选的距离增益函数，每次更新时重新取样，`ClearSpatial` 解除跟随。

同一 `AudioService` 上的播放器共享 `VoiceBudget.Limit`，默认 64。`ObjectVoiceLimit` 限制每个对象，`busLimits` 同时限制总线和子总线，同名总线采用已加载播放器中最小的限制。每次 `Post` 按音效层数和分支峰值预留声部，延时播放也会占用额度。这个预算只统计通过事件实例调度的音效。独立音乐、直接调用核心音效接口和绕过实例策略的旧式播放单独管理。

## 音乐与已有事件表

普通背景音乐在 `tracks` 中声明。`PlayMusic` 重复请求相同曲目和循环方式会保留进度，`StopMusic(TimeSpan)` 可淡出。命名曲目使用 `Music` 总线的音量和静音设置。`CurrentTrack` 可用于定位和读取 Tracker 行号。`QueueMusicAtRow(name, order, row)` 在首次观察到播放位置到达或跨过目标行的控制更新中切换，精度受更新频率影响。可调用 `CancelQueuedMusic()` 取消。

需要节拍同步时，可在命名事件中编排音乐。下例的 `Base` 和 `Drums` 是资源清单中的 `wind.binary` 资源。调用 `player.Post("Battle")` 开始播放，`player.SetState("Scene", "Rush")` 在下一拍切换，`player.SetParameter("Intensity", 1)` 提高鼓声音量。

```json
{
  "parameters": { "Intensity": 0 },
  "events": {
    "Battle": {
      "bus": "Music",
      "play": {
        "type": "musicSwitch", "group": "Scene", "state": true,
        "default": "Calm", "sync": "beat",
        "cases": {
          "Calm": {
            "type": "musicSegment", "tempo": 120, "durationMs": 8000,
            "tracks": [{ "media": "Base" }]
          },
          "Rush": {
            "type": "musicSegment", "tempo": 120, "durationMs": 8000,
            "tracks": [
              { "media": "Base" },
              { "media": "Drums", "curves": [
                { "parameter": "Intensity", "property": "volumeDb", "points": [[0, -24], [1, 0]] }
              ] }
            ]
          }
        }
      }
    }
  }
}
```

`musicPlaylist` 用 `items` 排列片段。切换规则支持 `immediate`、`beat`、`bar`、`grid`、`marker` 和 `exit`。片段可以设置 `entryMs`、`exitMs`、`markers` 和 `gridMs`。轨道曲线支持音量、低通和高通。同步短乐句的 `stingers` 配置见 [NamedMusic 测试](../../../tests/WindEngine.Tests/InteractiveAudio/AudioBankTests.cs)。

需要按节拍切换、前奏与尾奏、过渡段或同步插入短乐句时，编译器还接受带 `nodes` 的版本 1 数字事件表。音乐片段使用 `musicSegment` 和 `musicTrack`，可通过 `musicPlaylist`、`musicSwitch`、过渡规则和 `Trigger` 组织。在资源包中，`media` 的值为资源 ID。音乐片段使用 `wind.binary` 中的 WAV 或 Ogg 数据，普通短音效用 `wind.sound`。可运行示例见 [MusicClock](../../../tests/WindEngine.Tests/InteractiveAudio/AudioBankTests.cs) 和[过渡测试](../../../tests/WindEngine.Tests/InteractiveAudio/MusicEntryChecks.cs)。

## 诊断与迁移

在 `Post` 前订阅 `Notification`，在更新阶段接收开始、停止、抢占、完成、事件准备失败以及音乐的入口、出口、过渡完成、标记、节拍和小节通知。音乐通知的 `Frame` 是该音乐程序的混音采样帧位置，输出设备还可能有缓冲延时。普通曲目的播放进度通过 `CurrentTrack.Position` 读取。

在应用线程调用 `CaptureDiagnostics()`，可查看音效实际声部数、预留额度、总线占用、缓存字节数、流缓冲欠载次数，以及当前音乐片段、拍号位置和计划切换帧。诊断面板的 `DiagnosticsPage.Audio` 汇总已挂载播放器。UiGallery 中按 F8 切换页面。

已有独立数字事件表和相对媒体路径时，可调用 `AudioEventPlayer.Load(resources, open, manifestPath, musicDevice: device)`。这个入口按需打开 WAV 和 Ogg，调用方持有播放器并负责每帧调用 `player.Update(elapsed)`。迁移到资源包时，将路径映射为资源 ID，再通过 `AudioService.LoadBank` 接管生命周期。

其他格式的音频包由项目在构建前转换为事件表和媒体文件。分发前请分别核对转换工具、事件数据、音乐和录音的许可。引擎的 MIT 许可只覆盖相应的引擎代码。
