using System.Text.RegularExpressions;

namespace WindEngine.Samples.UiGallery;

internal sealed record GalleryLesson(string Document, bool HasPreview, string Section = null, string Detail = null, bool FixedPreview = false)
{
    private const string start = "快速开始";
    private const string platforms = "平台与发布";
    private const string graphics = "图形";
    private const string graphics2d = graphics + "/2D 绘制";
    private const string graphics3d = graphics + "/3D 绘制";
    private const string rendering = graphics + "/渲染管线";

    internal static readonly string[] Groups =
        [start, graphics, "动画与特效", "UI", "输入", "资源与语言", "音视频", "系统", "扩展", platforms];
    internal static readonly Uri RepositoryFiles = new("https://github.com/YingFengTingYu/WindEngine/blob/main/");

    internal string Read()
    {
        string markdown = ReadFile(Document);
        if (Detail == null)
            return markdown;
        if (Section == null)
        {
            // The gallery already displays the title of a standalone platform guide.
            string body = Regex.Replace(markdown, @"\A# [^\n]*\n+", "");
            return $"{Detail}\n\n{UseStarterProjectPaths(body)}";
        }

        string heading = $"## {Section}\n";
        int begin = markdown.IndexOf(heading, StringComparison.Ordinal);
        if (begin < 0)
            throw new InvalidDataException($"找不到 {Document} 中的章节 {Section}。");

        begin += heading.Length;
        int end = markdown.IndexOf("\n## ", begin, StringComparison.Ordinal);
        return $"### 图形后端与宿主\n\n{Detail}\n\n从 Beacon 根目录开始。入口项目放在 " +
            $"`{EntryDirectory}/`，引用 `../../src/Beacon.Client/Beacon.Client.csproj`，并加入 `Beacon.slnx`。" +
            "引擎包版本沿用根目录的 `Directory.Build.props`。从仓库示例复制入口时，让应用工厂创建 `Beacon.Client.FirstGame`。\n\n" +
            UseStarterProjectPaths(markdown[begin..(end < 0 ? markdown.Length : end)].Trim());
    }

    private string EntryDirectory => Section is "SDL2" or "SDL3" ? "hosts" : "platforms";

    private string UseStarterProjectPaths(string markdown)
    {
        const string platformProject = @"Game\.(iOS\.Legacy|OpenHarmony|MacCatalyst|Windows|Android|Switch|macOS|tvOS|iOS|Uwp|SDL2|Web)";
        return Regex.Replace(
                Regex.Replace(markdown, $@"(?<![\w./]){platformProject}(?=[/\s\u0060])", $"{EntryDirectory}/Beacon.$1"),
                platformProject, "Beacon.$1")
            .Replace("$PWD/Beacon.", $"$PWD/{EntryDirectory}/Beacon.", StringComparison.Ordinal)
            .Replace("chmod +x hosts/Beacon.SDL2", "chmod +x Beacon.SDL2", StringComparison.Ordinal)
            .Replace("../Game.Core/Game.Core.csproj", "../../src/Beacon.Client/Beacon.Client.csproj", StringComparison.Ordinal)
            .Replace("Game.Core", "Beacon.Client", StringComparison.Ordinal)
            .Replace("GameApp", "FirstGame", StringComparison.Ordinal)
            .Replace("WINDENGINE_VERSION", "$(WindEngineVersion)", StringComparison.Ordinal);
    }

    internal Uri ResolveLink(string target)
    {
        string path = Document.StartsWith("Lessons/", StringComparison.Ordinal) ? $"samples/UiGallery/src/UiGallery.Client/{Document}" : Document;
        return new(new Uri(RepositoryFiles, path), target);
    }

    internal static string ReadFile(string path)
    {
        using Stream stream = typeof(GalleryLesson).Assembly.GetManifestResourceStream(path)
            ?? throw new InvalidDataException($"缺少教程文件 {path}。");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().ReplaceLineEndings("\n");
    }

    internal static IEnumerable<GalleryDemo> CreateCatalog()
    {
        yield return Lesson("introduction", start, "WindEngine 简介", "了解引擎的应用模型、目标系统和 C# 开发方式。",
            "点左右按钮，观察输入、模拟位置和逻辑坐标怎样一起变化。");
        yield return Lesson("development", start, "配置开发环境", "安装 SDK 和平台工具，配置包源，编译第一个项目。");
        yield return Lesson("start-2d", start, "你的第一个 2D 游戏", "创建入口，然后运行一个可移动的角色。",
            "按住方向键或点击画面下方的按钮来移动角色。",
            Starter("NuGet.Config"), Starter("Directory.Build.props"), Starter("Beacon.slnx"),
            Starter("src/Beacon.Simulation/Beacon.Simulation.csproj"), Starter("src/Beacon.Simulation/PlayerMotion.cs"),
            Starter("src/Beacon.Client/Beacon.Client.csproj"), Starter("src/Beacon.Client/FirstGame.cs"),
            Starter("assets/main.pack.json"), Starter("assets/controls.txt"),
            Starter("platforms/Beacon.Windows/Beacon.Windows.csproj"),
            new GallerySnippet("platforms/Beacon.Windows/Program.cs", """
            using Beacon.Client;
            using WindEngine;
            using WindEngine.Graphics.Rendering;
            using WindEngine.Platforms.Windows;

            var options = new WindowOptions("Beacon", WindowsHost.GetGameDataRoot("Beacon"))
            {
                Width = 960,
                Height = 540,
                Backend = GraphicsBackend.Direct3D11
            };
            using var host = new WindowsHost(options);
            host.Run(services => new FirstGame(services));
            """));
        yield return Lesson("start-3d", start, "你的第一个 3D 游戏", "把第二个应用接到同一个宿主，绘制可旋转的立体场景。",
            "拖动转速或点「暂停」，观察前后两个物体的遮挡。",
            Starter("src/Beacon.Client/FirstScene.cs"), Starter("platforms/Beacon.Windows/Program.cs"));
        yield return Lesson("game-loop", start, "游戏循环与屏幕", "安排初始化、固定更新、插值绘制和尺寸变化。",
            "拖动每帧耗时，比较固定逻辑步、插值余量和被丢弃的时间。");
        yield return Lesson("viewport", start, "视口与屏幕适配", "把设计画面映射到不同宽高比的窗口。",
            "调整窗口比例，切换 Fit、Expand、Cover 和 Stretch，观察边框与圆的变化。");
        yield return Lesson("platforms", platforms, "平台选择与发布", "比较图形后端、窗口类型和发布产物，再按平台开始。");

        const string desktop = "docs/platforms/桌面与UWP.md";
        const string mobile = "docs/platforms/Android与Web.md";
        const string apple = "docs/platforms/Apple.md";
        const string custom = "docs/platforms/OpenHarmony与Switch.md";
        yield return Platform("windows", "Windows", desktop, "Windows", "Direct3D 9 / 11 / 12、OpenGL、Vulkan",
            "Win32 桌面窗口，支持多显示器和无边框全屏。交付 EXE 所在的完整发布目录。");
        yield return Lesson("platform-linux", platforms, "Linux 原生桌面", "让 Beacon 在 X11 或 Wayland 上使用 OpenGL ES、OpenGL 或 Vulkan。", "",
            new GallerySnippet("platforms/Beacon.Linux/Beacon.Linux.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <OutputType>Exe</OutputType>
              </PropertyGroup>
              <ItemGroup>
                <ProjectReference Include="../../src/Beacon.Client/Beacon.Client.csproj" />
                <PackageReference Include="WindEngine.Platforms.Linux" Version="$(WindEngineVersion)" />
              </ItemGroup>
            </Project>
            """),
            new GallerySnippet("platforms/Beacon.Linux/Program.cs", """
            using Beacon.Client;
            using WindEngine.Graphics.Rendering;
            using WindEngine.Platforms.Linux;

            var host = new LinuxHost(new LinuxWindowOptions
            {
                Title = "Beacon",
                ApplicationId = "org.example.beacon",
                WindowSystem = args.Contains("--wayland") ? LinuxWindowSystem.Wayland : LinuxWindowSystem.X11,
                Backend = GraphicsBackend.Auto
            });
            host.Run(services => new FirstGame(services));
            """));
        yield return Platform("sdl2", "SDL2", desktop, "SDL2", "OpenGL、OpenGL ES、Vulkan",
            "SDL2 桌面窗口，适用于 Windows、Linux、macOS。检查目标系统的图形驱动、原生库和 libc。");
        yield return Platform("sdl3", "SDL3", desktop, "SDL3", "SDL GPU · Direct3D 12、Metal、Vulkan",
            "通过 SDL3 选择桌面驱动，发布时保留动态库和着色器转换依赖。");
        yield return Platform("uwp", "UWP", desktop, "UWP", "Direct3D 11 / 12",
            "系统管理 CoreWindow，游戏处理可见性和尺寸变化。交付按清单签名的 MSIX。");
        yield return Platform("android", "Android", mobile, "Android", "OpenGL ES、Vulkan",
            "Activity 持有渲染 Surface。处理旋转、安全区、暂停恢复和 Surface 重建。交付 APK 或 AAB。");
        yield return Platform("web", "Web", mobile, "Web", "WebGL、WebGPU",
            "HTML Canvas 由网页布局控制。处理设备像素比、标签页可见性和首次手势解锁音频。交付整个静态站点。");
        yield return Platform("ios", "iOS", apple, "iOS", "Metal、OpenGL ES",
            "UIKit 场景与屏幕安全区。使用匹配的 Mac、Xcode 与 iOS 工作负载。交付模拟器 APP 或真机 IPA。");
        yield return Platform("visionos", "visionOS", "docs/platforms/visionOS.md", null, "Metal",
            "在 Apple 芯片 Mac 上构建可调整大小的 UIKit 窗口，发布到模拟器或真机。",
            "先从 WindEngine 仓库根目录运行示例。接入 Beacon 时，在 `platforms/Beacon.visionOS` 建立 " +
            "`net11.0` 入口，引用 `../../src/Beacon.Client/Beacon.Client.csproj`，并加入 `Beacon.slnx`。");
        yield return Platform("tvos", "tvOS", apple, "tvOS", "Metal、OpenGL ES",
            "UIKit 全屏电视场景，检查安全边距、遥控器默认焦点和返回路径。使用匹配的 Mac、Xcode 与 tvOS 工作负载。");
        yield return Platform("maccatalyst", "Mac Catalyst", apple, "Mac Catalyst", "Metal",
            "UIKit 管理 macOS 桌面窗口。使用匹配的 Mac、Xcode 与 Mac Catalyst 工作负载。交付 APP 或签名 PKG。");
        yield return Platform("macos", "macOS", apple, "macOS", "Metal、OpenGL",
            "AppKit 桌面窗口，检查 Retina 缩放、窗口尺寸和激活变化。使用匹配的 Mac、Xcode 与 macOS 工作负载。");
        yield return Platform("ios-legacy", "旧 iOS", apple, "旧 iOS", "OpenGL ES",
            "使用 net11.0-ioslegacy 和 iPhoneOS 9.3 SDK。Gallery 在 GLKView 中使用 GLES 2.0，可发布 ARMv7、ARM64 或双架构 IPA。");
        yield return Platform("openharmony", "OpenHarmony", custom, "OpenHarmony", "OpenGL ES、OpenGL、Vulkan",
            "ArkTS 页面用 XComponent 提供 Surface。交付包含原生库和资源的签名 HAP。");
        yield return Platform("switch", "Switch", custom, "Switch", "Deko3d、OpenGL",
            "libnx 全屏输出，检查掌机、底座和手柄变更。NRO / NSP 随 RomFS 交付。");

        yield return Platform("vita", "PlayStation Vita", "docs/platforms/Vita.md", null, "GXM",
            "使用 net11.0-vita 与对应工作负载构建 VPK。");
        yield return Lesson("platform-more", platforms, "更多桌面、电视与主机", "选择 BSD、Haiku、Tizen TV、PS4、Windows.Legacy 和 WP7 的入口与工具链。");

        yield return Lesson("drawing-2d", graphics2d, "从 OnDraw 开始", "组合颜色、图元、文字和带透明度的精灵。",
            "拖动滑块改变贴图旋转角度。", new GallerySnippet("DrawImageTransform", """
            // 在 FirstGame.OnDraw 末尾，sprite 来自持有中的图片租约。
            var transform = Transform2D.Identity;
            transform.Scale(.53f, .53f);
            transform.RotateDeg(30f);
            graphics.DrawImageTransform(sprite, ref transform,
                bounds.X + bounds.Width / 2f, bounds.Y + bounds.Height / 2f);
            """));
        foreach (var lab in GraphicsLab.All)
            yield return Lesson(lab.Id, graphics2d, lab.Title, lab.Description,
                "", lab.Examples.Select(example => example.Snippet).ToArray());
        yield return Lesson("graphics-api", graphics2d, "DrawingContext API 索引", "按用途查找绘制方法、常用重载、状态和画布的借用方式。");
        yield return Lesson("drawing-3d", graphics3d, "3D 顶点、网格与深度", "在离屏目标绘制透视网格，理解矩阵和深度测试。",
            "拖动转速或点「暂停」，观察前后两个物体的遮挡。", Starter("src/Beacon.Client/FirstScene.cs"));
        yield return Lesson("models", graphics3d, "glTF 与骨骼模型", "导入 glTF / GLB，创建动画实例并采样动作。",
            "在静态模型和骨骼模型之间切换，比较姿势。", new GallerySnippet("SkinnedModelInstance", """
            // 场景字段，类型来自 WindEngine.Resources 和 WindEngine
            private ResourceLease<SkinnedModel>? model;
            private SkinnedModelInstance? actor;
            private float seconds;

            // 初始化时注册一次，assets 是已挂载目录的访问类
            SkinnedModelModule.Register(this);
            model = assets.BeaconRig.Load();
            actor = model.Value.CreateInstance();

            // OnUpdate
            seconds += (float)elapsed.TotalSeconds;
            actor!.Sample(0, seconds, loop: true);

            // OnDraw
            actor!.Draw(world, viewProjection);

            // OnDispose
            actor?.Dispose();
            model?.Dispose();
            """));
        yield return Lesson("render-target", rendering, "离屏渲染与效果", "把一组命令绘制到纹理，再在界面里组合。",
            "比较普通目标与请求 4× MSAA 的目标。", new GallerySnippet("CreateSceneRenderTarget", """
            // 类字段，导入 WindEngine.Graphics.Imaging
            private DeviceImage? target;

            // OnInitialize
            target = Render.CreateSceneRenderTarget(480, 270, enableMsaa: true);

            // OnDraw
            using (var scope = Render.BorrowGraphics(target))
            {
                var g = scope.Graphics;
                g.Clear(new Color(16, 24, 38));
                g.Color = Color.White;
                g.FillRect(220, 115, 40, 40);
            }
            graphics.DrawImage(target!, 24, 24);

            // OnDispose
            target?.Dispose();
            """));
        yield return Lesson("device", rendering, "图形后端与设备能力", "查询当前驱动提供的网格、计算和多重采样接口。",
            "切换请求的采样方式，核对渲染目标实际采用的样本数。");
        yield return Lesson("effects", rendering, "WindFX 与多渲染目标", "用 RenderEffect 把同一批图元写入两张纹理。",
            "移动滑块，观察主贴图和细节贴图如何共享几何位置。", new GallerySnippet("TwoTargets.slang", ReadFile("TwoTargets.slang")));
        yield return Lesson("compute", rendering, "计算着色器", "用 Slang 在 GPU 上生成动态等高线，并在同一帧呈现。",
            "调整时间推进速度，或暂停观察等高线。预览会显示设备的计算能力。",
            new GallerySnippet("Contours.slang", ReadFile("Contours.slang")), new GallerySnippet("Dispatch", """
            ComputeGroupSize threads = pipeline.WorkgroupSize;
            uint groupsX = (width + threads.X - 1) / threads.X;
            uint groupsY = (height + threads.Y - 1) / threads.Y;
            compute.WriteBuffer(parameters, parameterBytes);
            compute.Dispatch(bindings, groupsX, groupsY);
            // 随后让 UiImageNode 采样绑定的存储纹理。
            """));
        yield return Lesson("animation", "动画与特效", "序列帧与骨骼动画", "用时间推进帧号，了解 2D 骨架和 3D 蒙皮的区别。",
            "调整帧率或暂停，再逐帧查看图集里的四帧。",
            new GallerySnippet("DrawImageCel", """
            // 字段 double cursor 初值为 0。OnUpdate 中推进帧号。
            if (playing)
                cursor = (cursor + elapsed.TotalSeconds * framesPerSecond) % sheet.GetCelCount();

            // OnDraw 中只读整数部分。
            graphics.DrawImageCel(sheet, destination, (int)cursor);
            """));
        yield return Lesson("spine", "动画与特效", "Spine 2D 骨骼动画", "构建骨架与图集资源，再用 SpineNode 播放。",
            "启用 Spine 的构建中可以切换待机和弹跳动作。", new GallerySnippet("SpineNode", """
            SpineModule.Register(app);
            // 场景字段持有 lease 和 renderer，节点移除后释放。
            var lease = spineAssets.Beacon.Load();
            var renderer = new SpineRenderer(app.Render, app.Resources);
            var animation = lease.Value.CreateAnimation();
            animation.SetAnimation("idle", loop: true);
            var node = page.Add(new SpineNode(animation, renderer) { Layout = UiLayoutSpec.Fill() });
            // 在 OnUpdate 调用 node.Update((float)elapsed.TotalSeconds)。
            """));
        yield return Lesson("particles", "动画与特效", "Cocos 粒子", "加载粒子资产并控制发射与消散。",
            "调整发射速率。点击停止发射，已有粒子仍会飞行。");

        yield return Lesson("ui", "UI", "界面入门", "从根节点搭建界面，了解布局、输入和绘制顺序。",
            "点击「发送信号」，再用 Tab 或手柄移动到「清零」并确认。", new GallerySnippet("UiButtonNode", """
            // 放在 FirstGame.OnInitialize 末尾，复用 captionFont。
            var page = UI.ScreenRoot.RootNode.Add(new UiSafeAreaNode());
            var font = captionFont;
            var stack = page.Add(new UiStackPanelNode
            {
                Layout = UiLayoutSpec.Top(16, 64, 16, 160),
                Orientation = UiOrientation.Vertical,
                HorizontalContentAlignment = UiHorizontalAlignment.Stretch,
                Spacing = 8
            });
            int count = 0;
            var label = stack.Add(new UiLabelNode
            {
                Font = font, Text = "已点击 0 次", Layout = new UiLayoutSpec { Height = 40 }
            });
            var send = stack.Add(new UiButtonNode
            {
                Font = font, Text = "发送信号", Layout = new UiLayoutSpec { Height = 44 }
            });
            send.Activated = _ => label.Text = $"已点击 {++count} 次";
            stack.Add(new UiButtonNode
            {
                Font = font, Text = "清零", Layout = new UiLayoutSpec { Height = 44 },
                Activated = _ => { count = 0; label.Text = "已点击 0 次"; }
            });
            """));
        yield return Lesson("ui-api", "UI", "控件与服务索引", "按用途查找引擎公开的控件、布局、根节点与交互服务。");
        yield return Lesson("ui-lifecycle", "UI", "页面、焦点与无障碍", "管理整屏界面的生命周期、命中测试、焦点和朗读。",
            "点击任意按钮或用 Tab 切换焦点，观察无障碍名称和根坐标。");
        yield return Lesson("resources", "资源与语言", "资源构建与租约", "把源文件构建为 catalog 和 bundle，在场景中加载和释放。",
            "加载和释放贴图，查看它在目录中的资源 ID。",
            new GallerySnippet("gallery.pack.json", ReadFile("gallery.pack.json")));
        yield return Lesson("resource-delivery", "资源与语言", "图集、分包与交付", "组织首包和场景内容，加载、更新并挂载资源快照。",
            "再借一份相同的贴图，逐个归还，观察实际租约数和驻留状态。");
        yield return Lesson("textures", "资源与语言", "纹理、像素与采样", "放大低分辨率纹理，比较纹素边界和线性采样。",
            "切换最近邻与线性采样，拖动滑块比较同一块像素的边缘。");
        yield return Lesson("localization", "资源与语言", "语言表与回退", "切换资源语言表，观察地区文字和回退。",
            "切换中文、英文或日文，再查看没有翻译的键。", new GallerySnippet("SetCulture", """
            Localization.SetCulture("ja", assets.Japanese.Id, assets.English.Id);
            title.Text = Localization.Translate("TITLE");
            """));
        yield return Lesson("input", "输入", "键盘、指针与手柄", "比较 LogicalPosition 与像素坐标，查看 HandledByUI、输入重置和手柄状态。",
            "移动鼠标或触摸，比较像素和逻辑坐标。点按钮观察 UI 是否接收了事件。");
        yield return Lesson("input-routing", "输入", "动作、焦点与触控", "把原始设备状态映射为游戏动作，避免菜单和游戏重复响应。",
            "点跳跃或按空格，再打开菜单试一次。按住空格只触发一次。");
        yield return Lesson("audio", "音视频", "音效、音乐与空间声音", "播放 WAV 音效与音乐，控制声像、音量与播放进度。",
            "先点击播放，再尝试改变音量或让短音效从左、右声道发出。",
            new GallerySnippet("SoundClip / MusicTrack", """
            // 字段，类型来自 WindEngine.Resources 和 WindEngine.Audio.Playback
            private ResourceLease<SoundClip>? sound;
            private ResourceLease<MusicTrack>? theme;
            private SoundInstance? voice;

            // OnInitialize，assets 是媒体目录的访问类
            if (Audio != null)
            {
                sound = assets.Chime.Load();
                voice = sound.Value.CreateReusableInstance();
                theme = assets.Theme.Load();
            }

            // 按钮回调中
            if (voice?.Play(looping: false) == false)
                Console.WriteLine("当前没有空闲音效通道");
            theme?.Value.Play(loop: true);

            // OnDispose
            voice?.Dispose();
            theme?.Dispose();
            sound?.Dispose();
            """));
        yield return Lesson("audio-spatial", "音视频", "空间音效与距离衰减", "用 Apply3D 移动单声道声源，听方位与距离变化。",
            "点试听，拖动上方滑块调整纵深，下方滑块改变左右位置。白点是听者，绿点是声源。");
        yield return Lesson("audio-formats", "音视频", "混音、格式与麦克风", "选择素材格式，处理混音通道、后台恢复与权限。",
            "点击播放音乐，分别调节总音量和单曲音量，比较合成结果。");
        yield return Lesson("video", "音视频", "装载和播放视频", "将视频打包后交给播放器，控制暂停、循环与跳转。",
            "播放或暂停视频，点击「回到开头」检查跳转。");
        yield return Lesson("storage", "系统", "存档与设置", "写入和读取小型玩家存档，区分设置、资源和缓存。",
            "修改文字、保存，再重新打开课程读取。");
        yield return Lesson("async", "系统", "异步任务与应用线程", "处理异步加载、进度、取消与退出。",
            "开始分步加载，尝试中途取消。完成后显示异步取得的贴图。");
        yield return Lesson("testing", "系统", "玩法测试与帧预算", "给纯逻辑写可复现的输入序列，检查边界和更新频率。",
            "切换每秒更新次数，运行同一组移动、松键与边界测试。");
        yield return Lesson("system-services", "系统", "窗口、通知与宿主能力", "处理窗口变化、后台状态、系统链接与消息。",
            "拖动窗口边缘，查看宿主的像素尺寸、安全区和服务能力。");
        yield return Lesson("extensions", "扩展", "可选包、模组与热更新", "按需接入构建插件、第三方运行时、热更新和玩家模组。",
            "选择要接入的功能，查看项目引用和 Gallery 当前的运行条件。");
        yield return Lesson("mods", "扩展", "模组、资源包与热更新", "区分玩法 Hook、资源覆盖与首包补丁，了解各自的验证方法。");
    }

    private static GalleryDemo Lesson(string id, string group, string title, string description, string hint = "",
        params GallerySnippet[] snippets) => new(id, group, title, description, hint, snippets,
            new($"Lessons/{id}.md", hint.Length > 0 || GraphicsLab.All.Any(lab => lab.Id == id)));

    private static GalleryDemo Platform(string id, string name, string document, string section, string backends, string window,
        string note = null)
        => new($"platform-{id}", platforms, name, $"{backends} · {window}", "", [],
            new(document, false, section, $"**图形 API**　{backends}\n\n**窗口与交付**　{window}" +
                (note == null ? "" : $"\n\n{note}")));

    private static GallerySnippet Starter(string path) => new(path, ReadFile($"Starter/{Path.GetFileName(path)}"));
}
