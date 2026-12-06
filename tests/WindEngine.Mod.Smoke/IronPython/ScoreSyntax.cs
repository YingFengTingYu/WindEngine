using IronPython.Compiler;
using IronPython.Compiler.Ast;
using IronPython.Runtime;
using Microsoft.Scripting;
using Microsoft.Scripting.Hosting.Providers;
using Microsoft.Scripting.Runtime;
using TokenKind = IronPython.Compiler.TokenKind;

public static partial class IronPythonProbe
{
    private const string ScoreSource = """
        def award(kills, combo):
            score = 0
            for streak in range(1, kills + 1):
                score += 10 * streak
            return score + max(0, combo - 1) * 5

        score = award(kills, combo)
        """;

    public static void TokenizeScore()
    {
        var tokenizer = new Tokenizer();
        using var reader = new StringReader(ScoreSource);
        tokenizer.Initialize(null, reader, null, SourceLocation.MinValue);
        int depth = 0, indents = 0, dedents = 0, returns = 0;
        for (int i = 0; i < ScoreSource.Length; i++)
        {
            Token token = tokenizer.GetNextToken();
            switch (token.Kind)
            {
                case TokenKind.Indent: depth++; indents++; break;
                case TokenKind.Dedent: depth--; dedents++; break;
                case TokenKind.KeywordReturn:
                    if (depth != 1) throw new InvalidOperationException("Return must follow the loop in the function body.");
                    returns++;
                    break;
            }

            var span = tokenizer.TokenSpan;
            string image = token.Image.Replace("\r", "\\r").Replace("\n", "\\n");
            Console.WriteLine($"{span.Start}+{span.Length} depth={depth} {(int)token.Kind} {image}");
            if (token.Kind == TokenKind.EndOfFile)
            {
                if (depth != 0 || indents != 2 || dedents != 2 || returns != 1)
                    throw new InvalidOperationException("Unexpected nesting in the scoring source.");
                return;
            }
        }
        throw new InvalidOperationException("The scoring source did not produce an end-of-file token.");
    }

    public static void ParseScore()
    {
        var engine = CreateEngine(noImportLib: true);
        var language = (PythonContext)HostingHelpers.GetLanguageContext(engine);
        var source = language.CreateSnippet(ScoreSource, SourceCodeKind.File);
        var options = (PythonCompilerOptions)engine.GetCompilerOptions();
        var context = new CompilerContext(source, options, ErrorSink.Default);
        using var parser = Parser.CreateParser(context, (PythonOptions)language.Options);
        PythonAst tree = parser.ParseFile(makeModule: true);

        var statements = ((SuiteStatement)tree.Body).Statements;
        var function = (FunctionDefinition)statements[0];
        var body = ((SuiteStatement)function.Body).Statements;
        var loop = (ForStatement)body[1];
        var returned = (ReturnStatement)body[2];
        var assignment = (AssignmentStatement)statements[1];
        if (parser.ErrorCode != 0 || statements.Count != 2 || body.Count != 3 || function.Parameters.Count != 2)
            throw new InvalidOperationException("Unexpected scoring syntax tree.");

        Console.WriteLine($"{function.Name}({function.Parameters[0].Name},{function.Parameters[1].Name})");
        Console.WriteLine($"for {((NameExpression)loop.Left).Name} in {((NameExpression)((CallExpression)loop.List).Target).Name}");
        Console.WriteLine($"return {returned.Expression.GetType().Name}");
        Console.WriteLine($"{((NameExpression)assignment.Left[0]).Name} = {((NameExpression)((CallExpression)assignment.Right).Target).Name}");
    }
}
