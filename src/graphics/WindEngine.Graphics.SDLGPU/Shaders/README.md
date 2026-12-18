# SDL GPU 内置着色器

运行库从本目录嵌入六组 SPIR-V、DXIL 和 MSL。应用构建时无需安装 Slang。修改 `.slang` 后在 Windows x64 的仓库根目录执行以下命令。

```powershell
dotnet run --project tools/WindEngine.Pack -- shaders . --backend sdlgpu
```

[BasicShaderCompiler](../../../../tools/WindEngine.Shaders.Build/BasicShaderCompiler.cs) 用 Slangc.NET 生成 SPIR-V 1.0，使用行主序矩阵和 O3 优化。实例化网格选择 `Mesh.vert.slang` 的 `instancedMain`，其余入口为 `main`。内置源码中的 `vk::binding` 已按 SDL GPU 排列。构建工具用 SDL_shadercross 生成 DXIL 和 MSL，运行时按设备选择。Metal 源码的入口为 `main0`。

修改后同时提交源文件和三种生成文件。自定义效果参见 [SDL GPU 离线着色器](../../../../docs/资源构建.md#sdl-gpu-离线着色器)。
