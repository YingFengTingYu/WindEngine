using Avalonia.Controls;
using Avalonia.Layout;
using System.Text.Json;
using System.Text.Json.Serialization;
using WindEngine.Graphics.Imaging;
using WindEngine.ResourcePacks;

namespace WindEngine.PackStudio;

public sealed partial class StudioWindow
{
    private static readonly JsonSerializerOptions Fields = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true
    };

    private static string Optional(TextBox box) => string.IsNullOrWhiteSpace(box.Text) ? null : box.Text.Trim();
    private static int? Number(TextBox box) => Optional(box) is string text ? int.Parse(text) : null;
    private static TextBox Input(object value = null, string hint = null) => new() { Text = value?.ToString() ?? "", PlaceholderText = hint };
    private static TextBox JsonField<T>(T value, string example) where T : class => new()
    {
        Text = value == null ? "" : JsonSerializer.Serialize(value, Fields),
        PlaceholderText = example, AcceptsReturn = true, MinHeight = 70, MaxHeight = 155,
        TextWrapping = Avalonia.Media.TextWrapping.Wrap
    };

    private static Grid Pair(Control first, Control second)
    {
        var grid = new Grid { ColumnDefinitions = new("*,12,*") };
        Grid.SetColumn(second, 2);
        grid.Children.Add(first);
        grid.Children.Add(second);
        return grid;
    }

    private async Task EditAtlases()
    {
        var choose = new ComboBox { ItemsSource = new[] { "＋ 新建图集" }
            .Concat(project.Atlases.Select(a => $"{a.Id}   ·   {a.Images.Length} 张")).ToArray() };
        var id = Input(null, "图集 ID");
        var group = Input(null, "分组");
        var format = Input(null, "默认 " + project.TextureFormat);
        var size = Input(null, "最大尺寸 2048");
        var padding = Input(null, "填充 1 像素");
        var mipmaps = new CheckBox { Content = "生成多级纹理（mipmaps）" };
        var search = Input(null, "筛选图片 ID 或替换目标");
        var list = new StackPanel { Spacing = 2 };
        var selection = new List<(PackAsset Asset, CheckBox Check)>();
        var count = new TextBlock();
        PackAtlas original = null;
        void Count() => count.Text = $"已选 {selection.Count(i => i.Check.IsChecked == true)} 张，共 {selection.Count} 张";
        void Filter()
        {
            foreach (var (_, check) in selection)
                check.IsVisible = check.Content.ToString().Contains(search.Text?.Trim() ?? "", StringComparison.OrdinalIgnoreCase);
        }
        void Select()
        {
            original = choose.SelectedIndex > 0 ? project.Atlases[choose.SelectedIndex - 1] : null;
            id.Text = original?.Id ?? "";
            group.Text = original?.Group ?? "main";
            format.Text = original?.Format ?? "";
            size.Text = original?.MaxSize?.ToString() ?? "";
            padding.Text = original?.Padding?.ToString() ?? "";
            mipmaps.IsChecked = original?.Mipmaps == true;
            list.Children.Clear();
            selection.Clear();
            void Add(PackAsset asset, bool selected)
            {
                var check = new CheckBox { Content = asset.Id + (asset.Target == null ? "" : "  →  " + asset.Target),
                    IsChecked = selected, HorizontalAlignment = HorizontalAlignment.Stretch };
                check.IsCheckedChanged += (_, _) => Count();
                list.Children.Add(check);
                selection.Add((asset, check));
            }
            if (original != null)
                foreach (var sprite in original.Images) Add(sprite.ToAsset(original.Group), true);
            foreach (var asset in project.Resources.Where(a => a.Type == "wind.image" && a.Version == 1 &&
                !Path.GetExtension(a.Source).Equals(".ktx2", StringComparison.OrdinalIgnoreCase)))
                Add(asset, false);
            Count();
            Filter();
        }

        search.TextChanged += (_, _) => Filter();
        choose.SelectionChanged += (_, _) => Select();
        var current = (AssetList.SelectedItem as Row)?.Asset;
        var owner = current == null ? null : StudioAssets.Owner(project, current.Id);
        choose.SelectedIndex = owner == null ? 0 : Array.IndexOf(project.Atlases, owner) + 1;
        Select();
        var members = new StackPanel { Spacing = 6 };
        members.Children.Add(search);
        members.Children.Add(new ScrollViewer { Content = list, Height = 104 });
        members.Children.Add(count);
        if (!await Dialog("图集管理", "应用", ("选择图集", choose), ("图集 ID 与分组", Pair(id, group)),
            ("纹理格式与缩小采样", Pair(format, mipmaps)), ("最大尺寸与边缘填充（像素）", Pair(size, padding)),
            ("勾选图片加入图集。取消勾选可移出，全部移出即解散。", members)))
            return;
        var selected = selection.Where(i => i.Check.IsChecked == true).Select(i =>
        {
            try { return PackSprite.FromAsset(i.Asset); }
            catch (InvalidDataException)
            {
                throw new InvalidDataException($"请先在“资源属性”中清除 {i.Asset.Id} 的单图纹理设置和图片属性。");
            }
        }).ToArray();
        if (original == null && selected.Length == 0) throw new InvalidDataException("请先导入并勾选至少一张图片。");
        var updated = new PackAtlas(id.Text.Trim(), group.Text.Trim(), selected, Optional(format), Number(size),
            Number(padding), mipmaps.IsChecked == true ? true : null);
        var candidate = StudioAssets.SetAtlas(project, original, updated);
        candidate.Validate(profile);
        project = candidate;
        Update(true);
    }

    private async Task EditAsset()
    {
        if (AssetList.SelectedItem is not Row { Asset: { } asset } row) return;
        bool image = asset.Type == "wind.image";
        var atlas = StudioAssets.Owner(project, asset.Id);
        var fields = new List<(string, Control)>();
        var group = Input(asset.Group);
        if (atlas == null) fields.Add(("分组", group));
        else fields.Add(("所属图集", new TextBlock { Text = atlas.Id + "  ·  纹理和分组请在图集管理中修改" }));

        var width = Input(asset.LogicalWidth);
        var height = Input(asset.LogicalHeight);
        var cols = Input(asset.Cols, "默认 1");
        var rows = Input(asset.Rows, "默认 1");
        var x = Input(asset.OffsetX, "默认 0");
        var y = Input(asset.OffsetY, "默认 0");
        var animation = JsonField(asset.AnimInfo, """{"type":"loop","frameDelay":5}""");
        var format = Input(asset.Format, "默认 " + project.TextureFormat);
        var size = Input(asset.MaxSize, "默认 " + project.MaxTextureSize);
        var resize = new CheckBox { Content = "超过尺寸上限时缩小图片", IsChecked = asset.Oversize == "resize" };
        var mipmaps = new CheckBox { Content = "生成多级纹理（mipmaps）", IsChecked = asset.Mipmaps == true };
        if (image)
        {
            if (asset.Target == null)
                fields.AddRange([("逻辑宽度与高度", Pair(width, height)), ("列数与行数", Pair(cols, rows)),
                    ("水平与垂直偏移", Pair(x, y))]);
            fields.Add(("分格动画 animInfo（JSON，替换图留空则继承）", animation));
            if (atlas == null)
                fields.AddRange([("纹理格式", format), ("最大尺寸", size), ("超大图片", resize), ("缩小采样", mipmaps)]);
        }
        var properties = JsonField(asset.Properties, image ? """{"colorSpace":"linear"}""" :
            asset.Type == "wind.font" ? """{"face_index":0}""" : "{}");
        if (atlas == null)
        {
            if (image) fields.Add(("图片属性（JSON）  colorSpace、KTX2 的 alpha", properties));
            else if (asset.Type == "wind.font") fields.Add(("字体属性（JSON）  face_index、layout_metrics", properties));
            else if (profile.AllowedProperties?.TryGetValue(asset.Type, out var names) == true)
                fields.Add(("扩展属性（JSON）  " + string.Join("、", names), properties));
        }
        if (!await Dialog("资源属性 · " + asset.Id, "应用", fields.ToArray())) return;
        var updated = asset with
        {
            Group = group.Text.Trim(), LogicalWidth = Number(width), LogicalHeight = Number(height),
            Cols = Number(cols), Rows = Number(rows), OffsetX = Number(x), OffsetY = Number(y),
            Format = Optional(format), MaxSize = Number(size), Mipmaps = mipmaps.IsChecked == true ? true : null,
            Oversize = resize.IsChecked == true ? "resize" : null,
            AnimInfo = Optional(animation) is string anim ? JsonSerializer.Deserialize<ImageAnimationDefinition>(anim, Fields) : null,
            Properties = Optional(properties) is string json ? JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json, Fields) : null
        };
        var candidate = StudioAssets.Change(project, asset.Id, updated);
        candidate.Validate(profile);
        project = candidate;
        Update(true, row.Label);
    }
}
