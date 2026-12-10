## 一个线程算一个像素

下面的预览用两座移动的「山」算出高度，再把等高位置着色。先按暂停，观察线条。继续后，CPU 只写入尺寸和时间，整张 RGBA8 图由 GPU 生成。

<!-- preview -->

1. 读取 `Render.ComputeDevice`，再检查 `SupportsStorageImages`。
2. 从 `.windfx` 建立管线。按着色器的布局创建常量缓冲和储存纹理，绑定名要和 Slang 一样。
3. 工作组数用像素尺寸除以 `WorkgroupSize` 并向上取整。着色器里检查像素坐标，跳过图像外的线程。
4. 在绘制 UI 前派发。UI 直接采样 GPU 输出。

<!-- code: Dispatch -->

Direct3D 11 需要 FL 11.0，Direct3D 12 需要 SM 6.0。GL 需要 4.3+，GLES 需要 3.1+。此外还有 Vulkan、Metal、WebGPU 和 Switch Deko3d 路径。D3D9 和 WebGL 可打开课程，计算预览会说明缺少的能力。

下面是完整的 Slang 源文件。

<!-- code: Contours.slang -->

修改仓库中的同一份文件后，在仓库根目录重新生成变体：

```powershell
dotnet run --project tools/WindEngine.Pack -c Release -- effect samples/ComputeShader/shaders/Contours.windfx.json samples/ComputeShader/shaders/Contours.windfx
```

[单独运行 ComputeShader 示例](../../../../../samples/ComputeShader/README.md)

## 输出一组数值

着色器用 `RWStructuredBuffer<float>` 输出时，给它绑定 `ComputeBufferKind.Storage` 的缓冲。缓冲区的 stride 与单个元素的大小一致。CPU 要读回结果才调用 `ReadBufferAsync`。像上面的等高线一样直接把结果交给下一道 GPU 绘制，就可以省掉读回。

```csharp
using var result = compute.CreateBuffer(ComputeBufferKind.Storage,
    elementCount * sizeof(float), stride: sizeof(float));
using var bindings = compute.CreateBindings(pipeline, new ComputeBinding("Result", result));
uint groupSize = pipeline.WorkgroupSize.X;
compute.Dispatch(bindings, ((uint)elementCount + groupSize - 1) / groupSize);
await compute.ReadBufferAsync(result, readback);
```

这里的管线只绑定名为 `Result` 的输出，`readback` 是覆盖整个缓冲的字节数组。常驻的管线、绑定和缓冲可以在初始化时建一次，切场景时在渲染线程释放。用 `Limits.MaxDispatchGroups` 检查单次派发够不够，超出时分批并把偏移传给着色器。
