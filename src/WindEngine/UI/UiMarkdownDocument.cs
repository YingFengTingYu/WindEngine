using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using System.Globalization;
using System.Text;

namespace WindEngine.UI;

internal sealed class UiMarkdownDocument
{
    [Flags]
    internal enum Face { Normal = 0, Strong = 1, Emphasis = 2, Code = 4 }
    internal sealed record Span(string Text, Face Face, int Link, string ImageSource = null);
    internal sealed record Paragraph(int Indent, int Quotes, string Marker, int Heading = 0, bool Code = false, bool Rule = false)
    {
        internal readonly List<Span> Spans = [];
    }

    private static readonly MarkdownPipeline pipeline = new MarkdownPipelineBuilder().DisableHtml().Build();
    internal readonly List<Paragraph> Paragraphs = [];
    internal readonly List<(string Label, string Target)> Links = [];

    internal UiMarkdownDocument(string source)
    {
        var document = Markdown.Parse(source, pipeline);
        ReadBlocks(document, 0, 0, null);
    }

    private void ReadBlocks(ContainerBlock blocks, int indent, int quotes, string marker)
    {
        foreach (var block in blocks)
        {
            switch (block)
            {
                case LinkReferenceDefinitionGroup:
                    continue;
                case QuoteBlock quote:
                    ReadBlocks(quote, indent, quotes + 1, marker);
                    break;
                case ListBlock list:
                    int.TryParse(list.OrderedStart, CultureInfo.InvariantCulture, out int ordinal);
                    foreach (ListItemBlock item in list)
                    {
                        string bullet = list.IsOrdered ? (ordinal++).ToString(CultureInfo.InvariantCulture) + "." : "•";
                        ReadBlocks(item, indent + 1, quotes, bullet);
                    }
                    break;
                case CodeBlock code:
                    var pre = new Paragraph(indent, quotes, marker, Code: true);
                    pre.Spans.Add(new(code.Lines.ToString(), Face.Code, -1));
                    Paragraphs.Add(pre);
                    break;
                case ThematicBreakBlock:
                    Paragraphs.Add(new(indent, quotes, marker, Rule: true));
                    break;
                case LeafBlock { Inline: { } content }:
                    var paragraph = new Paragraph(indent, quotes, marker, block is HeadingBlock h ? h.Level : 0);
                    ReadInline(content, paragraph.Spans, Face.Normal, -1);
                    Paragraphs.Add(paragraph);
                    break;
                case ContainerBlock nested:
                    ReadBlocks(nested, indent, quotes, marker);
                    break;
            }
            marker = null;
        }
    }

    private void ReadInline(ContainerInline content, List<Span> spans, Face face, int link, bool alternative = false)
    {
        foreach (var item in content)
        {
            switch (item)
            {
                case LiteralInline literal:
                    spans.Add(new(literal.Content.ToString(), face, link));
                    break;
                case HtmlEntityInline entity:
                    spans.Add(new(entity.Transcoded.ToString(), face, link));
                    break;
                case CodeInline code:
                    spans.Add(new(code.Content, face | Face.Code, link));
                    break;
                case LineBreakInline br:
                    spans.Add(new(br.IsHard ? "\n" : " ", face, link));
                    break;
                case EmphasisInline emphasis:
                    var emphasisFace = emphasis.DelimiterCount == 1 ? Face.Emphasis : Face.Strong;
                    ReadInline(emphasis, spans, face | emphasisFace, link, alternative);
                    break;
                case AutolinkInline auto:
                    string target = auto.IsEmail ? "mailto:" + auto.Url : auto.Url;
                    spans.Add(new(auto.Url, face, alternative ? -1 : AddLink(auto.Url, target)));
                    break;
                case LinkInline reference when reference.IsImage:
                    var alt = new List<Span>();
                    ReadInline(reference, alt, face, -1, alternative: true);
                    spans.Add(new(string.Concat(alt.Select(s => s.Text)), face, link, reference.Url ?? ""));
                    break;
                case LinkInline reference:
                    if (alternative)
                    {
                        ReadInline(reference, spans, face, -1, alternative: true);
                        break;
                    }
                    int start = spans.Count;
                    int index = AddLink("", reference.Url ?? "");
                    ReadInline(reference, spans, face, index);
                    var label = new StringBuilder();
                    for (int i = start; i < spans.Count; i++) label.Append(spans[i].Text);
                    Links[index] = (label.ToString(), Links[index].Target);
                    break;
                case ContainerInline nested:
                    ReadInline(nested, spans, face, link, alternative);
                    break;
            }
        }
    }

    private int AddLink(string label, string target)
    {
        Links.Add((label, target));
        return Links.Count - 1;
    }
}
