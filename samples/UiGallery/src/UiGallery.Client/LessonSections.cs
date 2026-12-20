using System.Text;
using System.Text.RegularExpressions;

namespace WindEngine.Samples.UiGallery;

internal static class LessonSections
{
    internal sealed record Block(string Markdown = null, GallerySnippet Source = null, GraphicsExample Sample = null);
    internal sealed record Section(string Title, List<Block> Blocks, string ParentTitle = null);
    private static readonly Regex marker = new(@"^<!-- (preview|code|graphics)(?:: (.+?))? -->$");

    // Split only at block boundaries. Markdown tables, fenced code and lists keep their original context.
    internal static List<Section> Parse(GalleryDemo demo, GraphicsLab lab)
    {
        List<Section> sections = [];
        Section current = new("概览", []);
        var pending = new HashSet<GallerySnippet>(demo.Snippets);
        var markdown = new StringBuilder();
        bool fenced = false;
        foreach (string line in demo.Lesson.Read().Split('\n'))
        {
            if (line.StartsWith("```", StringComparison.Ordinal))
                fenced = !fenced;
            if (!fenced && (line.StartsWith("## ", StringComparison.Ordinal) || line.StartsWith("### ", StringComparison.Ordinal)))
            {
                Flush();
                // A heading followed immediately by a subheading still has a title and a link target.
                string parent = current.Blocks.Count == 0 && line.StartsWith("### ", StringComparison.Ordinal)
                    && current.Title != "概览" ? current.Title : null;
                if (current.Blocks.Count > 0)
                    sections.Add(current);
                current = new(line.TrimStart('#', ' ').Replace("`", ""), [], parent);
                continue;
            }
            if (fenced || marker.Match(line) is not { Success: true } match)
            {
                markdown.AppendLine(line);
                continue;
            }
            Flush();
            string[] names = match.Groups[2].Value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (match.Groups[1].Value == "code")
            {
                foreach (var snippet in names.Length == 0 ? demo.Snippets : names.Select(name => demo.Snippets.Single(item => item.TypeName == name)))
                    AddSnippet(snippet);
            }
            else if (match.Groups[1].Value == "graphics")
            {
                foreach (string name in names)
                    AddSnippet(lab.Examples.Single(example => example.Snippet.Name == name).Snippet);
            }
        }
        Flush();
        foreach (var snippet in demo.Snippets)
            AddSnippet(snippet);
        if (current.Blocks.Count > 0)
            sections.Add(current);
        return sections;

        void Flush()
        {
            string text = markdown.ToString().Trim();
            if (text.Length > 0)
                current.Blocks.Add(new(Markdown: text));
            markdown.Clear();
        }

        void AddSnippet(GallerySnippet snippet)
        {
            if (pending.Remove(snippet))
                current.Blocks.Add(lab == null ? new(Source: snippet) : new(Sample: lab.Examples.Single(item => item.Snippet == snippet)));
        }
    }
}
