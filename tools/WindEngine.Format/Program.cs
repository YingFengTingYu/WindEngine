using System.Text;
using System.Xml;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Formatting;

string root = Path.GetFullPath(args.FirstOrDefault(argument => !argument.StartsWith("--")) ?? ".");
bool check = args.Contains("--check");
using AdhocWorkspace workspace = new();
Microsoft.CodeAnalysis.Options.OptionSet options = workspace.Options.WithChangedOption(FormattingOptions.UseTabs, LanguageNames.CSharp, false).WithChangedOption(FormattingOptions.TabSize, LanguageNames.CSharp, 4).WithChangedOption(FormattingOptions.IndentationSize, LanguageNames.CSharp, 4).WithChangedOption(FormattingOptions.NewLine, LanguageNames.CSharp, "\r\n");
int changes = 0;
foreach (string file in Enumerate(root))
{
    string extension = Path.GetExtension(file).ToLowerInvariant();
    if (extension is not (".cs" or ".csproj" or ".props" or ".targets" or ".slnx" or ".config" or ".xml" or ".plist" or ".appxmanifest"))
    {
        continue;
    }

    string original = File.ReadAllText(file);
    string formatted;
    if (extension == ".cs")
    {
        SyntaxNode syntax = CSharpSyntaxTree.ParseText(original, new CSharpParseOptions(LanguageVersion.CSharp14)).GetRoot();
        SyntaxNode normalized = new BlockFormatter().Visit(syntax);
        formatted = Formatter.Format(normalized, workspace, options).ToFullString().TrimEnd() + "\r\n";
    }
    else
    {
        XDocument document = XDocument.Parse(original);
        using MemoryStream output = new();
        using (XmlWriter writer = XmlWriter.Create(output, new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = true, IndentChars = "    ", NewLineChars = "\r\n", NewLineHandling = NewLineHandling.Replace, OmitXmlDeclaration = document.Declaration == null }))
        {
            document.Save(writer);
        }

        formatted = Encoding.UTF8.GetString(output.ToArray()).TrimEnd() + "\r\n";
    }

    formatted = System.Text.RegularExpressions.Regex.Replace(formatted, @"[\t ]+(?=\r?$)", string.Empty, System.Text.RegularExpressions.RegexOptions.Multiline);
    if (formatted != original)
    {
        changes++;
        if (!check)
        {
            File.WriteAllText(file, formatted, new UTF8Encoding(false));
        }
        else if (changes <= 20)
        {
            Console.WriteLine(Path.GetRelativePath(root, file));
        }
    }
}

Console.WriteLine($"{(check ? "Unformatted" : "Formatted")}: {changes} C# and XML files.");
return check && changes != 0 ? 1 : 0;
static IEnumerable<string> Enumerate(string directory)
{
    foreach (string file in Directory.EnumerateFiles(directory))
    {
        yield return file;
    }

    foreach (string child in Directory.EnumerateDirectories(directory))
    {
        if (Path.GetFileName(child) is "bin" or "obj" or ".git" or "artifacts" or "node_modules" or "licenses")
        {
            continue;
        }

        foreach (string file in Enumerate(child))
        {
            yield return file;
        }
    }
}

internal sealed class BlockFormatter : CSharpSyntaxRewriter
{
    private static StatementSyntax Block(StatementSyntax statement) => statement is BlockSyntax ? statement : SyntaxFactory.Block(statement);
    public override SyntaxNode VisitFileScopedNamespaceDeclaration(FileScopedNamespaceDeclarationSyntax node)
    {
        return VisitNamespaceDeclaration(SyntaxFactory.NamespaceDeclaration(node.Name).WithExterns(node.Externs).WithUsings(node.Usings).WithMembers(node.Members).WithLeadingTrivia(node.GetLeadingTrivia()).WithTrailingTrivia(node.GetTrailingTrivia()));
    }

    public override SyntaxNode VisitIfStatement(IfStatementSyntax node)
    {
        IfStatementSyntax result = (IfStatementSyntax)base.VisitIfStatement(node);
        result = result.WithStatement(Block(result.Statement));
        if (result.Else is { Statement: not IfStatementSyntax } alternative)
        {
            result = result.WithElse(alternative.WithStatement(Block(alternative.Statement)));
        }

        return result;
    }

    public override SyntaxNode VisitForStatement(ForStatementSyntax node) => ((ForStatementSyntax)base.VisitForStatement(node)).WithStatement(Block((StatementSyntax)Visit(node.Statement)));
    public override SyntaxNode VisitForEachStatement(ForEachStatementSyntax node) => ((ForEachStatementSyntax)base.VisitForEachStatement(node)).WithStatement(Block((StatementSyntax)Visit(node.Statement)));
    public override SyntaxNode VisitForEachVariableStatement(ForEachVariableStatementSyntax node) => ((ForEachVariableStatementSyntax)base.VisitForEachVariableStatement(node)).WithStatement(Block((StatementSyntax)Visit(node.Statement)));
    public override SyntaxNode VisitWhileStatement(WhileStatementSyntax node) => ((WhileStatementSyntax)base.VisitWhileStatement(node)).WithStatement(Block((StatementSyntax)Visit(node.Statement)));
    public override SyntaxNode VisitDoStatement(DoStatementSyntax node) => ((DoStatementSyntax)base.VisitDoStatement(node)).WithStatement(Block((StatementSyntax)Visit(node.Statement)));
    public override SyntaxNode VisitUsingStatement(UsingStatementSyntax node) => ((UsingStatementSyntax)base.VisitUsingStatement(node)).WithStatement(Block((StatementSyntax)Visit(node.Statement)));
}
