using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using WindEngine.Build;
using WindEngine.ResourcePacks;
using WindEngine.Resources;

namespace WindEngine.PackStudio
{
    public sealed partial class StudioWindow : Window
    {
        private sealed record Row(string Label, string Type, string Group, PublicAsset Target, PackAsset Asset, ResourceVariant Variant = null);
        private PackManifest project;
        private GameProfile profile;
        private string directory, projectFile;
        private DirectoryInfo sandbox;
        private bool dirty, closing, busy;
        private Bitmap bitmap;
        private Button filter;

        public StudioWindow()
        {
            InitializeComponent();
            filter = All;
            AssetList.ItemTemplate = new FuncDataTemplate<Row>((row, _) => row == null ? new Border() : RowControl(row));
            AssetList.SelectionChanged += (_, _) => Inspect();
            Search.TextChanged += (_, _) => RefreshList();
            foreach (var button in new[] { All, Changed, Private })
            {
                button.Click += (_, _) => { filter = button; RefreshList(); };
            }

            Connect(NewProject, New);
            Connect(OpenProject, Open);
            Connect(SaveProject, Save);
            Connect(Settings, EditProject);
            Connect(ManageAtlases, EditAtlases);
            Connect(AssetSettings, EditAsset);
            Connect(Scripts, EditCode);
            Connect(Sample, async () =>
            {
                if (!await CanLeave())
                {
                    return;
                }

                var choose = new ComboBox { ItemsSource = new[] { "潮汐水晶  ·  资源包", "星光奖励  ·  Lua 模组" }, SelectedIndex = 0 };
                if (await Dialog("打开示例工程", "打开", ("示例", choose)))
                {
                    LoadSample(choose.SelectedIndex == 0 ? "Crystal" : "Glow");
                }
            });
            Connect(Verify, () => Compile(false));
            Connect(Export, () => Compile(true));
            Connect(AddAsset, AddPrivate);
            Connect(Replace, async () => { if (await Pick("选择素材", "*") is { } source) { Import(source); } });
            Connect(Reset, () =>
            {
                if (AssetList.SelectedItem is Row { Asset: { } item } row)
                {
                    project = StudioAssets.Change(project, item.Id, null);
                    Update(true, row.Label);
                }
                return Task.CompletedTask;
            });
            PreviewArea.AddHandler(DragDrop.DropEvent, (_, e) =>
            {
                try
                {
                    if (e.DataTransfer.TryGetFiles()?.FirstOrDefault()?.TryGetLocalPath() is { } path)
                    {
                        Import(path);
                    }
                }
                catch (Exception error) { Fail(error); }
            });
            Closing += async (_, e) =>
            {
                if (busy) { e.Cancel = true; return; }
                if (closing || !dirty)
                {
                    return;
                }

                e.Cancel = true;
                if (await CanLeave()) { closing = true; Close(); }
            };
            Closed += (_, _) => { bitmap?.Dispose(); RemoveSandbox(); };
            LoadSample("Crystal");
        }

        private void Connect(Button button, Func<Task> action) => button.Click += async (_, _) =>
        {
            if (busy)
            {
                return;
            }

            try { await action(); }
            catch (Exception ex) { Fail(ex); }
        };

        private static IBrush Color(string hex) => Brush.Parse(hex);
        private static string VariantLabel(Row row) => row.Variant is { } v
            ? $"{v.Locale ?? "通用"} / {v.Scale}×{(v.Quality == null ? "" : " / " + v.Quality)}"
            : "全部版本";

        private static Control RowControl(Row row)
        {
            bool active = row.Asset != null;
            var badge = new Border
            {
                CornerRadius = new(5),
                Padding = new(8, 4),
                VerticalAlignment = VerticalAlignment.Center,
                Background = Color(active ? "#DCF5ED" : "#F0F3F8"),
                Child = new TextBlock
                {
                    Text = active ? row.Target == null ? "私有" : "已替换" : "原版",
                    FontSize = 12,
                    Foreground = Color(active ? "#137B65" : "#66758D")
                }
            };
            var icon = new Border
            {
                Width = 36,
                Height = 36,
                CornerRadius = new(9),
                Background = Color("#E5EBFC"),
                Child = new PathIcon
                {
                    Width = 17,
                    Height = 17,
                    Foreground = Color("#4563CC"),
                    Data = Geometry.Parse(row.Type switch
                    {
                        "wind.image" => "M0,2 H24 V22 H0 Z M2,4 V19 L9,11 L13,16 L17,12 L22,18 V4 Z M15,8 A2,2 0 1 1 19,8 A2,2 0 1 1 15,8",
                        "wind.music" or "wind.sound" => "M8,4 L23,0 V18 A5,4 0 1 1 20,14 V6 L11,9 V20 A5,4 0 1 1 8,16 Z",
                        _ => "M2,2 H22 V5 H2 Z M2,9 H22 V12 H2 Z M2,16 H17 V19 H2 Z"
                    })
                }
            };
            var text = new StackPanel { Spacing = 3, Margin = new(11, 0, 6, 0) };
            text.Children.Add(new TextBlock { Text = row.Label, FontSize = 14, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
            text.Children.Add(new TextBlock { Text = row.Target?.Variants?.Length > 0 ? VariantLabel(row) : row.Type + "  ·  " + (row.Asset?.Group ?? row.Group), FontSize = 12, Foreground = Color("#73829A"), TextTrimming = TextTrimming.CharacterEllipsis });
            var layout = new Grid { ColumnDefinitions = new("Auto,*,Auto"), Margin = new(11, 11) };
            Grid.SetColumn(text, 1);
            Grid.SetColumn(badge, 2);
            layout.Children.Add(icon);
            layout.Children.Add(text);
            layout.Children.Add(badge);
            return layout;
        }

        private void Message(string text, bool error = false)
        {
            Status.Text = text;
            ToolTip.SetTip(Status, text);
            Status.Foreground = Color(error ? "#B72D45" : "#536580");
            StatusDot.Background = Color(error ? "#E14454" : "#249B82");
        }

        private void Fail(Exception ex) => Message("操作失败  ·  " + ex.GetBaseException().Message, true);

        private void RefreshList(string selected = null)
        {
            if (profile == null)
            {
                return;
            }

            selected ??= (AssetList.SelectedItem as Row)?.Label;
            var assets = project.AllAssets.ToArray();
            var atlasIds = project.Atlases.SelectMany(a => a.Images.Select(i => (i.Id, Atlas: a.Id)))
                .ToDictionary(i => i.Id, i => i.Atlas);
            var overrides = assets.Where(a => a.Target != null).ToDictionary(a => (a.Target, a.Variant));
            IEnumerable<Row> Targets(PublicAsset target)
            {
                yield return new(target.Id, target.Type, target.Group ?? "main", target,
                    overrides.GetValueOrDefault((target.Id, null)));
                foreach (var key in target.Variants ?? [])
                {
                    var row = new Row(target.Id, target.Type, target.Group ?? "main", target.ForVariant(key),
                        overrides.GetValueOrDefault((target.Id, key)), key);
                    yield return row with { Label = target.Id + " · " + VariantLabel(row) };
                }
            }
            var rows = profile.Resources.SelectMany(Targets)
                .Concat(assets.Where(a => a.Target == null).Select(a => new Row(a.Id, a.Type, a.Group, null, a)));
            AllCount.Text = (profile.Resources.Length + assets.Length - overrides.Count).ToString();
            ChangedCount.Text = overrides.Count.ToString();
            PrivateCount.Text = (assets.Length - overrides.Count).ToString();
            foreach (var button in new[] { All, Changed, Private })
            {
                button.Classes.Set("selected", filter == button);
            }

            ListTitle.Text = filter == Changed ? "已替换" : filter == Private ? "私有资源" : "全部资源";
            var visible = rows.Where(r => (filter == All || (filter == Changed ? r.Asset != null && r.Target != null : r.Target == null)) &&
                $"{r.Label} {VariantLabel(r)} {r.Type} {r.Group} {r.Asset?.Group} {atlasIds.GetValueOrDefault(r.Asset?.Id ?? "")}".Contains(Search.Text?.Trim() ?? "", StringComparison.OrdinalIgnoreCase)).ToArray();
            AssetList.ItemsSource = visible;
            Empty.IsVisible = visible.Length == 0;
            AssetList.SelectedItem = visible.FirstOrDefault(x => x.Label == selected) ?? visible.FirstOrDefault();
            Inspect();
        }

        private void Inspect()
        {
            Preview.Source = null;
            bitmap?.Dispose();
            bitmap = null;
            Inspector.IsVisible = AssetList.SelectedItem is Row;
            if (AssetList.SelectedItem is not Row row)
            {
                return;
            }

            AssetTitle.Text = row.Label;
            string size = row.Target?.Width is int w ? $"   /   {w} × {row.Target.Height} 逻辑尺寸" : "";
            var atlas = row.Asset == null ? null : StudioAssets.Owner(project, row.Asset.Id);
            Details.Text = row.Type + size + "   /   " + (row.Asset?.Group ?? row.Group) +
                (atlas == null ? "" : "   /   图集 " + atlas.Id);
            AssetSettings.IsVisible = row.Asset != null;
            Reset.IsEnabled = row.Asset != null;
            Reset.Content = row.Target == null ? "移除" : "恢复默认";
            Replace.Content = row.Asset == null ? "选择替换文件" : "更换文件";
            var file = row.Asset ?? (row.Variant == null ? null :
                project.AllAssets.FirstOrDefault(a => a.Target == row.Target.Id && a.Variant == null));
            SourceLabel.Text = file == null ? "当前使用游戏原始资源" :
                row.Asset == null ? "沿用全部版本 · " + file.Source : file.Source;
            PreviewHint.Text = file == null ? "拖入文件替换此资源" : Path.GetFileName(file.Source);
            if (file != null && Path.GetExtension(file.Source).Equals(".ktx2", StringComparison.OrdinalIgnoreCase))
            {
                PreviewHint.Text = "KTX2 纹理无法预览";
                return;
            }
            if (file == null || row.Type != "wind.image")
            {
                return;
            }

            try
            {
                using var input = File.OpenRead(PlayerPackBuilder.Source(directory, file.Source));
                bitmap = Bitmap.DecodeToWidth(input, 480);
                Preview.Source = bitmap;
                PreviewHint.Text = "";
            }
            catch (Exception ex) { PreviewHint.Text = "预览不可用"; Fail(ex); }
        }

        private void Update(bool changed, string selected = null)
        {
            dirty = changed;
            Title = (changed ? "* " : "") + project.Name + " — WindEngine Pack Studio";
            GameTitle.Text = profile.Name ?? profile.GameId;
            GameVersion.Text = "资源 API  " + profile.ResourceApiVersion;
            ProjectTitle.Text = project.Name + (changed ? "  *" : "");
            ProjectInfo.Text = project.Id + "    /    v" + project.Version + (sandbox != null ? "    /    示例工程" : "");
            Kind.Text = project.IsMod ? "模组   .wmod" : "资源包   .wpack";
            ExportText.Text = project.IsMod ? "导出模组" : "导出资源包";
            AddAsset.IsEnabled = profile.AdditionalTypes.Length != 0;
            Message(changed ? "有未保存的更改" : sandbox != null ? "可以直接修改示例，保存时将创建独立工程" : projectFile);
            RefreshList(selected);
        }

        private void RemoveSandbox()
        {
            if (sandbox == null)
            {
                return;
            }

            try { sandbox.Delete(true); } catch (IOException) { }
            sandbox = null;
        }

        private void LoadSample(string name)
        {
            string root = Path.Combine(AppContext.BaseDirectory, "Examples");
            var input = Path.Combine(root, name);
            var sample = PackManifest.Parse(File.ReadAllText(Path.Combine(input, "pack.json")));
            var game = GameProfile.Parse(File.ReadAllText(Path.Combine(root, "Island.wprofile")));
            var temp = Directory.CreateTempSubdirectory("pack-studio-");
            CopyProject(input, temp.FullName, sample);
            RemoveSandbox();
            sandbox = temp;
            LoadProject(game, sample, Path.Combine(temp.FullName, "pack.json"));
        }

        private void LoadProject(GameProfile game, PackManifest manifest, string file)
        {
            profile = game;
            project = manifest;
            projectFile = file;
            directory = Path.GetDirectoryName(file);
            filter = All;
            Search.Text = "";
            Update(false);
        }

        private static void CopyProject(string from, string to, PackManifest manifest)
        {
            foreach (string relative in manifest.AllAssets.Select(a => a.Source).Concat(manifest.Code).Distinct(StringComparer.Ordinal))
            {
                string file = PlayerPackBuilder.Source(from, relative);
                string target = Path.Combine(to, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                File.Copy(file, target);
            }
        }

        private string CopyAsset(string file, string folder = "assets")
        {
            Directory.CreateDirectory(Path.Combine(directory, folder));
            if ((File.GetAttributes(Path.Combine(directory, folder)) & FileAttributes.ReparsePoint) != 0)
            {
                throw new InvalidDataException("工程素材目录不可为链接。");
            }

            var target = folder + "/" + Path.GetFileName(file);
            if (File.Exists(Path.Combine(directory, target)))
            {
                target = folder + "/" + Guid.NewGuid().ToString("N")[..8] + "-" + Path.GetFileName(file);
            }

            PackManifest.CheckPath(target);
            File.Copy(file, Path.Combine(directory, target));
            return target;
        }

        private void Import(string file)
        {
            if (AssetList.SelectedItem is not Row row)
            {
                return;
            }

            if (row.Type == "wind.image" && !Path.GetExtension(file).Equals(".ktx2", StringComparison.OrdinalIgnoreCase))
            {
                using var stream = File.OpenRead(file);
                _ = StbImageSharp.ImageInfo.FromStream(stream) ?? throw new InvalidDataException("无法识别图片。");
            }
            var previous = row.Asset;
            string id = previous?.Id ?? (row.Variant == null ? row.Label.Replace(':', '_') : "asset_" + Guid.NewGuid().ToString("N"));
            var asset = previous != null ? previous with { Source = CopyAsset(file) } :
                new PackAsset(id, row.Type, CopyAsset(file), row.Target?.Id, row.Group, row.Target?.Version ?? 1) { Variant = row.Variant };
            var candidate = StudioAssets.Change(project, previous?.Id, asset);
            candidate.Validate(profile);
            project = candidate;
            Update(true, row.Label);
        }

        private async Task Compile(bool export)
        {
            project.Validate(profile);
            string output = export ? await Destination("导出", project.Id + project.Extension, project.Extension) : null;
            if (export && output == null)
            {
                return;
            }

            if (export && !output.EndsWith(project.Extension, StringComparison.OrdinalIgnoreCase))
            {
                output += project.Extension;
            }

            busy = true;
            Workspace.IsEnabled = false;
            Message(export ? "正在构建并校验…" : "正在编译并校验素材…");
            var scratch = export ? null : Directory.CreateTempSubdirectory("pack-check-");
            try
            {
                string target = output ?? Path.Combine(scratch.FullName, "preview" + project.Extension);
                await Task.Run(() => PlayerPackBuilder.Build(directory, project, profile, target));
                Message(export ? "导出成功  ·  " + target : $"校验通过  ·  {project.AllAssets.Count()} 项素材，{project.Code.Length} 个模组文件");
            }
            finally
            {
                Workspace.IsEnabled = true;
                busy = false;
                scratch?.Delete(true);
            }
        }
    }
}
