// Lists every string in the C# files named on the command line, as JSON: its words, with {0} for each value put in, and
// what it is used for. wording.mjs decides which are wording.
using System.Text;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

var found = new List<object>();
foreach (var file in args)
{
    var root = CSharpSyntaxTree.ParseText(File.ReadAllText(file)).GetRoot();
    foreach (var e in root.DescendantNodes().OfType<ExpressionSyntax>().Where(IsText))
    {
        // A chain of 'a' + b + "c" is one text; its parts aren't listed by themselves.
        var top = e.Ancestors().TakeWhile(a => a is BinaryExpressionSyntax b && b.IsKind(SyntaxKind.AddExpression) || a is ParenthesizedExpressionSyntax).OfType<BinaryExpressionSyntax>().LastOrDefault();
        ExpressionSyntax whole = top ?? e;
        if (top is not null && top.DescendantNodesAndSelf(n => n is BinaryExpressionSyntax or ParenthesizedExpressionSyntax).OfType<ExpressionSyntax>().First(IsText) != e) continue;
        var (text, holes) = (new StringBuilder(), new List<string>());
        Add(whole);
        found.Add(new { file, line = e.GetLocation().GetLineSpan().StartLinePosition.Line + 1, text = text.ToString(), holes, use = Use(whole) });

        void Add(ExpressionSyntax x)
        {
            switch (x)
            {
                case LiteralExpressionSyntax l when l.IsKind(SyntaxKind.StringLiteralExpression): text.Append(l.Token.ValueText); break;
                case InterpolatedStringExpressionSyntax i:
                    foreach (var c in i.Contents)
                        if (c is InterpolatedStringTextSyntax t) text.Append(t.TextToken.ValueText);
                        else if (c is InterpolationSyntax h) Hole(h.Expression);
                    break;
                case ParenthesizedExpressionSyntax p when p.Expression is BinaryExpressionSyntax: Add(p.Expression); break;
                case BinaryExpressionSyntax b when b.IsKind(SyntaxKind.AddExpression): Add(b.Left); Add(b.Right); break;
                default: Hole(x); break;
            }
        }
        void Hole(ExpressionSyntax x) { text.Append('{').Append(holes.Count).Append('}'); holes.Add(x.ToString()); }
    }
}
Console.OutputEncoding = new UTF8Encoding(false);
Console.Write(JsonSerializer.Serialize(found));

static bool IsText(ExpressionSyntax e) => e is InterpolatedStringExpressionSyntax || e.IsKind(SyntaxKind.StringLiteralExpression);

static string Use(ExpressionSyntax e)
{
    for (var n = e.Parent; n is not null; n = n.Parent)
        switch (n)
        {
            case AttributeSyntax a: return "attribute " + a.Name;
            case CaseSwitchLabelSyntax or ConstantPatternSyntax: return "compare";
            case BinaryExpressionSyntax b when b.IsKind(SyntaxKind.EqualsExpression) || b.IsKind(SyntaxKind.NotEqualsExpression): return "compare";
            case BracketedArgumentListSyntax: return "index";
            case ArgumentSyntax { Parent.Parent: InvocationExpressionSyntax i }: return "call " + i.Expression;
            case ArgumentSyntax { Parent.Parent: BaseObjectCreationExpressionSyntax o }: return "new " + (o as ObjectCreationExpressionSyntax)?.Type;
            case AssignmentExpressionSyntax s: return "set " + s.Left;
            case VariableDeclaratorSyntax v: return "var " + v.Identifier;
            case PropertyDeclarationSyntax p: return "property " + p.Identifier;
            case MethodDeclarationSyntax m: return "return " + m.Identifier;
            case LambdaExpressionSyntax or LocalFunctionStatementSyntax: return "return";
            case StatementSyntax s: return "statement " + s.Kind();
        }
    return "";
}
