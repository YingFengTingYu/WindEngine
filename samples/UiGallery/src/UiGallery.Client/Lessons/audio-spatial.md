## 先听方向，再听距离

试着把声源放在正前方 1 米，点击「试听」。让它移到左侧，再移到右侧，注意声像如何跨过中心。保持横向位置为 0，逐步增加前方距离。相同的音效会越来越轻。点「停止」结束循环。

<!-- preview -->

## 建立听者的坐标系

预览使用单声道的 `Chime`。下面的 `voice` 来自 `SoundClip.CreateReusableInstance()`。听者在原点，朝向负 Z，上方为正 Y。因此声源的 X 增大时会往右移。

```csharp
using WindEngine.Audio.Playback;

var listener = new AudioListener(new(0, 0, 0), new(0, 0, -1), new(0, 1, 0));
var source = new AudioEmitter(new(3, 0, -4), ReferenceDistance: 1);
voice.Apply3D(listener, source);
voice.Play(looping: true);
```

声源与听者的直线距离为 5 米，参考距离为 1 米，此时距离增益是 0.2。参考距离以内保持 1。调节总音量时还会叠加[混音增益](audio-formats)。

## 在更新中移动声源

每次位置变化都用新的 `AudioEmitter` 调用 `Apply3D`，同一实例可以继续播放。想听多普勒变化时再提供每秒米数表示的速度。两根朝向轴不能平行，点声源需要单声道素材。

退出场景时释放实例，再归还素材租约。若要将同一个实例切回普通按钮音效，可调用 `Clear3D()` 后使用[固定声像](audio)。
