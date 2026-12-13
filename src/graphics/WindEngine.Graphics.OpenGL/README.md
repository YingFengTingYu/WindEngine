# OpenGL、OpenGL ES 与 WebGL

`WindEngine.Graphics.OpenGL` 为三个后端提供 `net8.0` 和 `net10.0` 程序集，使用仓库内的原生绑定，不依赖 Silk.NET。仓库中的平台宿主仍面向 .NET 10。宿主通过 `OpenGLGraphicsDriver`、`OpenGLESGraphicsDriver` 或 `WebGLGraphicsDriver` 选择后端。

## 原生宿主

桌面与 GLES 共享批次、纹理、资源流和渲染目标实现。`Bindings/OpenGLApi.cs` 按上下文能力加载原生入口；平台宿主提供函数地址解析器，并负责上下文、窗口、交换缓冲和原生库生命周期。默认 framebuffer 由宿主提供，以支持 GLKView 等非零 framebuffer。

内置 shader 只负责基础绘制。可选模块通过 `RenderEffect` 加载自己的效果，Spine 的双颜色染色属于独立 Spine 包。Basis/UASTC 不在当前资源路径支持范围内。

## 浏览器

`WebGL/` 提供浏览器实现与 `IWebGLGraphicsHost`。Web 平台宿主及其 `wind-browser.mjs` 桥读取 Wasm 内存中的批次，执行 WebGL 调用；WebGPU 属于另一图形包。

C# 的 `WebGLDrawCommand` 与 JavaScript 的读取偏移必须同步修改。命令包含绘制状态和通用效果参数，不包含 Spine 或旧滤镜的专用字段。

## 验证

从仓库根目录运行：

```powershell
dotnet build src/graphics/WindEngine.Graphics.OpenGL -c Release -p:NuGetAudit=false
# 先按根 README 生成本地包；此示例只通过 NuGet 引用引擎。
dotnet run --project samples/Hello/platforms/Hello.Windows -c Release -p:NuGetAudit=false -- OpenGL 60
```

平台依赖及发布方法见[平台包与发布](../../../docs/平台包与发布.md)。
