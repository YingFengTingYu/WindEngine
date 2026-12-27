# 第三方组件与包归属

`packages.json` 是实际保留组件、原文哈希、来源和所属包的清单。`components/` 保存许可原文；Spine 的原文保留在模块目录。`node tools/licenses.mjs` 生成 MSBuild 项目项，`--check` 校验原文与打包配置。

每个普通 NuGet 包只携带本包直接使用或内嵌组件的声明。引用其他 WindEngine 包时不重复打包对方的许可证。例如 OpenGL 引用核心包，但它的包内不再复制核心字体、Vorbis、Stb 和 Zstandard 的声明。

游戏项目自行选择发布时随附的第三方声明及其位置。声明原文可在所引用 NuGet 包的 `licenses/` 目录中找到。

| 包 | 本包新增声明 |
| --- | --- |
| WindEngine | Noto 三字体、OpenType 语言映射、Vorbis、NLayer、Stb 图像/字体库、ZstdSharp/Zstandard、TextureCompressor 和 Basis Universal |
| WindEngine.Platforms.Windows | 移植的 SDL 手柄代码和数据库 |
| WindEngine.Hosts.SDL2 | SDL2 原生载荷 |
| WindEngine.Graphics.SDLGPU | SDL3、ppy.SDL3-CS、SDL_shadercross 及其原生依赖。macOS 的 vkd3d 对应源码见 SDL3-CS.MacOS.Shadercross 包内的 `licenses/sources/` |
| WindEngine.Platforms.BilibiliToy | [Bootsharp](components/Bootsharp/LICENSE.md) 和用于解压 WASM 的 [tiny-inflate](components/tiny-inflate/LICENSE)。Toy SDK 由容器提供或在运行时从官方地址加载 |
| WindEngine.Platforms.Web | 浏览器宿主使用的 Bootsharp |
| WindEngine.Platforms.Switch.Homebrew | libnx、Mesa、Nouveau |
| WindEngine.Graphics.Deko3d | deko3d |
| WindEngine.Graphics.Xna | 内嵌的 WP7 版 WindEngine 核心库及其依赖、ILBackport 手机运行库和 SharpZipLib 声明 |
| WindEngine.Animation.Spine | Spine Runtime |
| WindEngine.Particles.Cocos | Cocos2d-x 3.6 粒子算法的 MIT 许可和原文件版权声明 |
| WindEngine.Particles.Cocos.Build | Cocos plist 参数映射的 MIT 许可和原文件版权声明 |
| WindEngine.Audio.Tracker | OpenMPT、Opal |
| WindEngine.Mod.Build | Mono.Cecil |
| WindEngine.Mod.Lua | 内嵌的 LuaCSharp 运行时，以及其中的 Cysharp 和 .NET Foundation 源码声明 |
| WindEngine.Mod.JavaScript | Jint、Acornima |
| WindEngine.Shaders.Compiler | GXM 后端参考的 open-shacccg |
| WindEngine.Shaders.Build | SDL3、SDL_shadercross、DXC、Slang、glslang/SPIR-V 组件、HLSLcc、UAM、Vortice、SharpGen |

`WindEngine.Pack` 和 `WindEngine.Build` 随包复制完整打包器及依赖 DLL，因此显式包含对应组件的声明。它们是独立工具载荷，与普通库的依赖关系不同。

核心库使用 TextureCompressor 的托管编解码器和 C# UASTC 块转码器，随包提供 MIT、Apache 2.0 许可及来源说明。资源构建工具使用 BasisUniversal.NET 和 BasisUniversal.Native 编码 KTX2，许可随打包器分发。引擎库包不分发 .NET 运行时；最终应用使用的 SDK、运行时和额外原生库由发布项目确定，其声明应随该发布产物收集。
