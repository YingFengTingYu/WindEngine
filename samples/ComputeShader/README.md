# 计算着色器示例

Compute Contours 每帧用 Slang 计算着色器生成一张 640 × 360 的动态等高线图，再在同一帧显示这张 GPU 纹理。用 **Pause / Resume** 暂停或继续计算。界面显示正在使用的图形后端、工作组数和每组线程数。

所有平台共用 [ComputeApp](src/ComputeShader.Client/ComputeApp.cs)、[Slang 源码](shaders/Contours.slang)和预编译的 `Contours.windfx`。构建应用时会嵌入这个文件，无需安装着色器编译器。

## Windows

在仓库根目录运行。省略后端时使用 Direct3D11，省略帧数时窗口运行到手动关闭。传入帧数可用于冒烟验证。若设备缺少计算或 RGBA8 存储纹理能力，交互模式会显示原因，限帧模式会失败退出。

```powershell
dotnet run --project samples/ComputeShader/platforms/ComputeShader.Windows -- Direct3D11
dotnet run --project samples/ComputeShader/platforms/ComputeShader.Windows -- Direct3D12 60
dotnet run --project samples/ComputeShader/platforms/ComputeShader.Windows -- Vulkan 60
dotnet run --project samples/ComputeShader/platforms/ComputeShader.Windows -- OpenGL 60
dotnet run --project samples/ComputeShader/hosts/ComputeShader.SDL2 -- OpenGLES 60
dotnet run --project samples/ComputeShader/hosts/ComputeShader.SDL3 -- Direct3D12 60
dotnet run --project samples/ComputeShader/hosts/ComputeShader.SDL3 -- Vulkan 60
```

发布 Windows NativeAOT 可执行文件。

```powershell
dotnet publish samples/ComputeShader/platforms/ComputeShader.Windows -c Release -r win-x64 -o artifacts/compute-shader/win-x64
& ./artifacts/compute-shader/win-x64/ComputeShader.Windows.exe Direct3D11
```

生成 UWP 的未签名 MSIX。

```powershell
$publishDir = $PWD.Path.Replace('\', '/') + '/artifacts/compute-shader/uwp-win-x64/'
dotnet msbuild samples/ComputeShader/platforms/ComputeShader.Uwp/ComputeShader.Uwp.csproj -restore -t:WindUwpPackage `
    -p:Configuration=Release -p:RuntimeIdentifier=win-x64 -p:SelfContained=true `
    "-p:PublishDir=$publishDir" "-p:WindUwpOutput=${publishDir}ComputeShader.Uwp.msix"
```

签名和安装步骤见 [UWP 发布](../../docs/platforms/桌面与UWP.md#uwp)。

## 平台入口

原生平台项目位于 `platforms/ComputeShader.<平台>/`，SDL2、SDL3 入口位于 `hosts/ComputeShader.<宿主>/`。平台工作负载、打包及部署步骤见 [平台包与发布](../../docs/平台包与发布.md)。

| 平台入口 | 计算后端 |
| --- | --- |
| Windows | Direct3D11 FL 11.0、Direct3D12 SM 6.0、Vulkan、OpenGL |
| Uwp | Direct3D11 FL 11.0、Direct3D12 SM 6.0 |
| SDL2 | Vulkan、OpenGL、OpenGL ES 3.1+ |
| SDL3 | SDL GPU 自动选择，Windows 可用 D3D12 或 Vulkan，macOS 可用 Metal，Linux 可用 Vulkan |
| Android | Vulkan、OpenGL ES 3.1+ |
| iOS、macOS、MacCatalyst、tvOS | Metal |
| Web | WebGPU |
| OpenHarmony | OpenGL ES 3.1+、OpenGL、Vulkan，按设备和宿主选择 |
| Switch | Deko3d |

SDL3 入口使用包含 SPIR-V、DXIL 和 MSL 的[离线效果](../../docs/资源构建.md#sdl-gpu-离线着色器)。在 Linux 上可运行 `dotnet run --project samples/ComputeShader/hosts/ComputeShader.SDL3 -- Vulkan 60`，macOS 上将 `Vulkan` 换为 `Metal`。

桌面 OpenGL 需要 4.3+，或支持 `GL_ARB_compute_shader` 的 4.2。

UIGallery 的 iOS Legacy 宿主使用 OpenGL ES 2.0，因此没有对应的示例入口。SDL2 默认使用宿主的自动选择，也可按表显式指定后端。运行时以 [计算设备的能力检查](../../docs/wiki/图形后端.md#计算着色器)为准。

## Web 本地预览

安装与 SDK 匹配的 .NET 10 WASM 工作负载。下面使用 .NET 11 SDK 的 `wasm-tools-net10`。WebGPU 需要支持它的浏览器和安全上下文，来自 localhost 的预览可以直接使用。

```powershell
dotnet workload install wasm-tools-net10
$computeProject = 'samples/ComputeShader/platforms/ComputeShader.Web/ComputeShader.Web.csproj'
dotnet restore $computeProject -p:Configuration=Release --source https://api.nuget.org/v3/index.json
$wasmTools = dotnet msbuild $computeProject -p:Configuration=Release -getProperty:EmscriptenUpstreamBinPath
$env:PATH = $wasmTools.Trim() + [IO.Path]::PathSeparator + $env:PATH
dotnet publish $computeProject -c Release --no-restore
node tools/serve-web-sample.mjs samples/ComputeShader/platforms/ComputeShader.Web/bin/Release/site
```

打开 [本地示例](http://127.0.0.1:8765/)。

## 修改着色器

编辑 `shaders/Contours.slang` 后，在 Windows x64 上重新生成共用的二进制。参数声明、入口点和目标变体见 [WindFX 配置](shaders/Contours.windfx.json)。

```powershell
dotnet run --project tools/WindEngine.Pack -c Release -- effect samples/ComputeShader/shaders/Contours.windfx.json samples/ComputeShader/shaders/Contours.windfx
```

同时保留 Slang、WindFX 配置和生成的 `.windfx`。应用会通过反射取得 `[numthreads]` 的尺寸，并向上取整计算 dispatch 数量。着色器用 `SV_DispatchThreadID` 定位像素，并检查边界。
