using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using Avalonia.Platform.Storage;
using WindEngine.Build;
using WindEngine.ResourcePacks;

namespace WindEngine.PackStudio
{
    public sealed partial class StudioWindow
    {
        private async Task<string> Pick(string title, string pattern)
        {
            var result = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = title,
                AllowMultiple = false,
                FileTypeFilter = [new(title) { Patterns = [pattern] }]
            });
            return result.FirstOrDefault()?.TryGetLocalPath();
        }

        private async Task<string> Destination(string title, string file, string extension)
        {
            var result = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = title,
                SuggestedFileName = file,
                DefaultExtension = extension.TrimStart('.'),
                FileTypeChoices = [new(extension) { Patterns = ["*" + extension] }],
                ShowOverwritePrompt = true
            });
            return result?.TryGetLocalPath();
        }

        private async Task<bool> Dialog(string title, string confirm, params (string Label, Control Field)[] rows)
        {
            var window = new Window
            {
                Title = title,
                Width = 460,
                MaxHeight = 620,
                SizeToContent = SizeToContent.Height,
                CanResize = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Icon = Icon
            };
            var content = new StackPanel { Margin = new(24, 16, 24, 8), Spacing = 8 };
            foreach (var row in rows)
            {
                content.Children.Add(new TextBlock { Text = row.Label, Margin = new(0, 4, 0, 0), FontSize = 13, TextWrapping = TextWrapping.Wrap });
                row.Field.HorizontalAlignment = HorizontalAlignment.Stretch;
                content.Children.Add(row.Field);
            }
            var footer = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Spacing = 10,
                Margin = new(24, 8, 24, 16)
            };
            var cancel = new Button { Content = "取消", IsCancel = true };
            var ok = new Button { Content = confirm, Classes = { "primary" } };
            cancel.Click += (_, _) => window.Close(false);
            ok.Click += (_, _) => window.Close(true);
            footer.Children.Add(cancel);
            footer.Children.Add(ok);
            var layout = new Grid { RowDefinitions = new("*,Auto") };
            layout.Children.Add(new ScrollViewer { Content = content });
            Grid.SetRow(footer, 1);
            layout.Children.Add(footer);
            window.Content = layout;
            return await window.ShowDialog<bool>(this);
        }

        private async Task<bool> CanLeave() => !dirty ||
            await Dialog("工程尚未保存", "放弃更改", ("离开前请确认", new TextBlock { Text = "当前工程的未保存更改将丢失。" }));

        private static async Task<GameProfile> ReadGame(string file) => GameProfile.Parse(await File.ReadAllTextAsync(file));

        private async Task New()
        {
            if (!await CanLeave())
            {
                return;
            }

            string definition = await Pick("选择游戏定义文件", "*.wprofile");
            if (definition == null)
            {
                return;
            }

            var game = await ReadGame(definition);
            var name = new TextBox { Text = "我的资源包" };
            var id = new TextBox { Text = "author." + Guid.NewGuid().ToString("N")[..8].Insert(0, "pack") };
            if (!await Dialog("新建工程", "选择工程位置", ("名称", name), ("唯一 ID", id)))
            {
                return;
            }

            var manifest = new PackManifest { Name = name.Text.Trim(), Id = id.Text.Trim(), GameId = game.GameId, ResourceApiVersion = game.ResourceApiVersion };
            var file = await SaveNew(game, manifest);
            if (file == null)
            {
                return;
            }

            RemoveSandbox();
            LoadProject(game, manifest, file);
        }

        private async Task Open()
        {
            if (!await CanLeave())
            {
                return;
            }

            string file = await Pick("打开工程清单", "*.json");
            if (file == null)
            {
                return;
            }

            var manifest = PackManifest.Parse(await File.ReadAllTextAsync(file));
            string definition = Path.ChangeExtension(file, ".wprofile");
            if (!File.Exists(definition))
            {
                string[] found = Directory.GetFiles(Path.GetDirectoryName(file), "*.wprofile");
                definition = found.Length == 1 ? found[0] : await Pick("选择工程对应的游戏定义", "*.wprofile");
            }
            if (definition == null)
            {
                return;
            }

            var game = await ReadGame(definition);
            if (manifest.Resources?.Length != 0 || manifest.Atlases?.Length != 0 || manifest.Code?.Length != 0)
            {
                manifest.Validate(game);
            }
            else if (manifest.GameId != game.GameId || manifest.ResourceApiVersion != game.ResourceApiVersion)
            {
                throw new InvalidDataException("游戏定义与工程不匹配。");
            }

            RemoveSandbox();
            LoadProject(game, manifest, file);
        }

        private async Task<string> SaveNew(GameProfile game, PackManifest manifest)
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new() { Title = "选择父目录，将创建一个新工程文件夹" });
            if (folders.FirstOrDefault()?.TryGetLocalPath() is not { } parent)
            {
                return null;
            }

            var root = Path.Combine(parent, "Pack-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..4]);
            Directory.CreateDirectory(root);
            if (ReferenceEquals(manifest, project))
            {
                CopyProject(directory, root, manifest);
            }

            string file = Path.Combine(root, "pack.json");
            await File.WriteAllTextAsync(Path.ChangeExtension(file, ".wprofile"), game.ToJson());
            PlayerPackBuilder.Save(file, manifest);
            return file;
        }

        private async Task Save()
        {
            if (sandbox != null)
            {
                string saved = await SaveNew(profile, project);
                if (saved == null)
                {
                    return;
                }

                RemoveSandbox();
                projectFile = saved;
                directory = Path.GetDirectoryName(saved);
            }
            else
            {
                PlayerPackBuilder.Save(projectFile, project);
            }

            Update(false);
            Message("已保存  ·  " + projectFile);
        }

        private async Task EditProject()
        {
            var name = new TextBox { Text = project.Name };
            var id = new TextBox { Text = project.Id };
            var version = new TextBox { Text = project.Version };
            var format = new ComboBox
            {
                ItemsSource = new[] { "rgba8888", "rgba4444", "bc3", "bc7", "etc2-rgba", "astc6x6", "uastc" }
                .Append(project.TextureFormat).Distinct().ToArray(),
                SelectedItem = project.TextureFormat
            };
            var size = new TextBox { Text = project.MaxTextureSize.ToString() };
            if (!await Dialog("工程设置", "应用", ("名称", name), ("唯一 ID", id), ("版本", version), ("默认纹理格式", format), ("纹理尺寸上限", size)))
            {
                return;
            }

            var next = project with
            {
                Name = name.Text?.Trim(),
                Id = id.Text?.Trim(),
                Version = version.Text?.Trim(),
                TextureFormat = (string)format.SelectedItem,
                MaxTextureSize = int.Parse(size.Text)
            };
            if (!Version.TryParse(next.Version, out _) || string.IsNullOrWhiteSpace(next.Id) || string.IsNullOrWhiteSpace(next.Name))
            {
                throw new InvalidDataException("请输入名称、ID 和有效版本号。");
            }

            if (next.AllAssets.Any() || next.IsMod) next.Validate(profile);
            project = next;
            Update(true);
        }

        private async Task AddPrivate()
        {
            string path = await Pick("选择私有素材", "*");
            if (path == null)
            {
                return;
            }

            var id = new TextBox { Text = Path.GetFileNameWithoutExtension(path) };
            var type = new ComboBox { ItemsSource = profile.AdditionalTypes, SelectedIndex = 0 };
            if (!await Dialog("添加私有资源", "添加", ("包内 ID", id), ("资源类型", type)))
            {
                return;
            }

            var asset = new PackAsset(id.Text.Trim(), (string)type.SelectedItem, CopyAsset(path));
            var candidate = project with { Resources = [.. project.Resources, asset] };
            candidate.Validate(profile);
            project = candidate;
            Search.Text = "";
            filter = Private;
            Update(true, asset.Id);
        }

        private static string[] Lines(TextBox text) =>
            (text.Text ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        private async Task EditCode()
        {
            var code = new TextBox
            {
                Text = string.Join("\n", project.Code),
                AcceptsReturn = true,
                Height = 96,
                Watermark = "首行放置入口文件，留空则导出 .wpack"
            };
            var deps = new TextBox
            {
                Text = string.Join("\n", project.Dependencies.Select(d => $"{d.Id} {d.MinimumVersion}")),
                AcceptsReturn = true,
                Height = 80,
                Watermark = "example.common 1.0.0"
            };
            var browse = new Button { Content = "添加脚本、DLL 或数据文件…" };
            browse.Click += async (_, _) =>
            {
                try
                {
                    if (browse.GetVisualRoot() is not Window dialog)
                    {
                        return;
                    }

                    var files = await dialog.StorageProvider.OpenFilePickerAsync(new() { Title = "选择模组文件", AllowMultiple = true });
                    foreach (var f in files)
                    {
                        if (f.TryGetLocalPath() is { } local)
                        {
                            code.Text = string.Join("\n", Lines(code).Append(CopyAsset(local, "scripts")));
                        }
                    }
                }
                catch (Exception ex) { browse.Content = ex.Message; }
            };
            if (!await Dialog("模组文件与依赖", "应用", ("模组文件，每行一个工程相对路径", code),
                ("第一项须为 .lua、.js 或 .dll。工具只打包文件。", browse),
                ("依赖包，每行填写 ID 和最低版本号", deps)))
            {
                return;
            }

            var candidate = project with
            {
                Code = Lines(code),
                Dependencies = Lines(deps).Select(line =>
                {
                    var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length != 2)
                    {
                        throw new InvalidDataException("请用空格分隔 ID 和最低版本号。");
                    }

                    return new PackDependency(parts[0], parts[1]);
                }).ToArray()
            };
            if (candidate.IsMod || candidate.AllAssets.Any())
            {
                candidate.Validate(profile);
            }

            project = candidate;
            Update(true);
        }
    }
}
