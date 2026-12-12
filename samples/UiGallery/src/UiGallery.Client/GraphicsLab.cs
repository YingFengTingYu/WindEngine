using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Imaging;
using System.Runtime.CompilerServices;
using WindEngine.Fonts;

namespace WindEngine.Samples.UiGallery;

internal sealed record GraphicsLabFrame(float Amount, Image Sprite, Image Texture, Image Sheet, Image Panel,
    TrueTypeFont Font, Font SmallFont)
{
    internal const int Width = 480;
    internal const int Height = 230;
    internal const int MidX = Width / 2;
    internal const int MidY = Height / 2;
    internal static readonly Color Mint = new(98, 224, 189);
    internal static readonly Color Gold = new(255, 191, 91);
    internal static readonly FRect FullClip = new(0, 0, Width, Height);
    internal const string Paragraph = "Signal ready. 信标已就位。把这一段放进文本框，改变宽度就能看到换行位置改变。";
    internal Rect SpriteSource => new(0, 0, Sprite.Width, Sprite.Height);
    internal float Radians => (Amount - .5f) * MathF.PI * 2;

    internal Rect Centered(int width, int height) => new(MidX - width / 2, MidY - height / 2, width, height);
}

internal sealed record GraphicsExample(GallerySnippet Snippet, string Parameter, Action<DrawingContext, GraphicsLabFrame> Draw);

internal sealed partial record GraphicsLab(string Id, string Title, string Description, GraphicsExample[] Examples)
{
    internal static readonly GraphicsLab[] All = [Shapes(), Images(), Transforms(), Meshes(), Text(), State(), Clipping()];

    // The copyable fragment comes from the same lambda the preview uses.
    private static GraphicsExample Example(string api, string parameter, Action<DrawingContext, GraphicsLabFrame> draw,
        [CallerArgumentExpression(nameof(draw))] string source = "")
    {
        string code = source[(source.IndexOf("=>", StringComparison.Ordinal) + 2)..].Trim();
        if (code.StartsWith('{') && code.EndsWith('}'))
        {
            string[] lines = code[1..^1].ReplaceLineEndings("\n").Split('\n');
            var body = lines.Skip(1).Take(lines.Length - 2);
            int indentation = body.Where(line => line.Trim().Length > 0)
                .Min(line => line.Length - line.TrimStart().Length);
            code = string.Join('\n', body.Select(line => line[Math.Min(indentation, line.Length)..])).TrimEnd();
        }
        else
            code += ";";
        return new(new(api, code), parameter, draw);
    }
}
