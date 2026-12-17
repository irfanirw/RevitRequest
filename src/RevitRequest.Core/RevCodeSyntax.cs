using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace RevitRequest.Core;

public enum CodeClass { Plain, Keyword, ControlKeyword, Type, Method, String, Number, Comment, Preprocessor, Disabled }

public readonly record struct CodeSpan(int Start, int Length, CodeClass Class);

/// <summary>
/// Syntax colouring for the RevCode editor, from Roslyn's parser (no compilation needed, fast on every keystroke).
/// Types and methods are recognised from where a name appears (after <c>new</c>, in generics, before <c>(</c>, ...).
/// </summary>
public static class RevCodeSyntax
{
    static readonly HashSet<SyntaxKind> ControlKeywords =
    [
        SyntaxKind.IfKeyword, SyntaxKind.ElseKeyword, SyntaxKind.ForKeyword, SyntaxKind.ForEachKeyword, SyntaxKind.WhileKeyword,
        SyntaxKind.DoKeyword, SyntaxKind.SwitchKeyword, SyntaxKind.CaseKeyword, SyntaxKind.BreakKeyword, SyntaxKind.ContinueKeyword,
        SyntaxKind.ReturnKeyword, SyntaxKind.GotoKeyword, SyntaxKind.TryKeyword, SyntaxKind.CatchKeyword, SyntaxKind.FinallyKeyword,
        SyntaxKind.ThrowKeyword, SyntaxKind.YieldKeyword, SyntaxKind.InKeyword,
    ];

    static readonly HashSet<string> ContextualKeywords = ["var", "await", "async", "nameof", "dynamic", "get", "set", "init", "when", "record", "value"];

    public static List<CodeSpan> Classify(string code, int? revitVersion = null)
    {
        var symbols = revitVersion is int v
            ? Enumerable.Range(RevitLauncher.MinVersion, Math.Max(0, v - RevitLauncher.MinVersion + 1)).Select(x => $"REVIT{x}_OR_GREATER").Append($"REVIT{v}")
            : [];
        var tree = CSharpSyntaxTree.ParseText(code, new CSharpParseOptions(LanguageVersion.Latest, preprocessorSymbols: symbols));
        var root = tree.GetRoot();
        var spans = new List<CodeSpan>();

        foreach (var token in root.DescendantTokens(descendIntoTrivia: true))
        {
            foreach (var t in token.LeadingTrivia) Trivia(t, spans);
            var cls = ClassOf(token);
            if (cls != CodeClass.Plain && token.Span.Length > 0) spans.Add(new CodeSpan(token.SpanStart, token.Span.Length, cls));
            foreach (var t in token.TrailingTrivia) Trivia(t, spans);
        }
        return spans;
    }

    static void Trivia(SyntaxTrivia t, List<CodeSpan> spans)
    {
        var kind = t.Kind();
        var cls = kind switch
        {
            SyntaxKind.SingleLineCommentTrivia or SyntaxKind.MultiLineCommentTrivia => CodeClass.Comment,
            SyntaxKind.SingleLineDocumentationCommentTrivia or SyntaxKind.MultiLineDocumentationCommentTrivia => CodeClass.Comment,
            SyntaxKind.DisabledTextTrivia => CodeClass.Disabled,
            _ when t.IsDirective => CodeClass.Preprocessor,
            _ => CodeClass.Plain,
        };
        if (cls != CodeClass.Plain && t.Span.Length > 0) spans.Add(new CodeSpan(t.SpanStart, t.Span.Length, cls));
    }

    static CodeClass ClassOf(SyntaxToken token)
    {
        var kind = token.Kind();
        if (token.Parent is DirectiveTriviaSyntax || token.Parent?.Parent is DirectiveTriviaSyntax) return CodeClass.Preprocessor;
        if (ControlKeywords.Contains(kind)) return CodeClass.ControlKeyword;
        if (SyntaxFacts.IsKeywordKind(kind)) return CodeClass.Keyword;

        switch (kind)
        {
            case SyntaxKind.StringLiteralToken:
            case SyntaxKind.CharacterLiteralToken:
            case SyntaxKind.InterpolatedStringStartToken:
            case SyntaxKind.InterpolatedStringEndToken:
            case SyntaxKind.InterpolatedStringTextToken:
            case SyntaxKind.InterpolatedVerbatimStringStartToken:
            case SyntaxKind.InterpolatedSingleLineRawStringStartToken:
            case SyntaxKind.InterpolatedMultiLineRawStringStartToken:
            case SyntaxKind.InterpolatedRawStringEndToken:
            case SyntaxKind.SingleLineRawStringLiteralToken:
            case SyntaxKind.MultiLineRawStringLiteralToken:
            case SyntaxKind.Utf8StringLiteralToken:
                return CodeClass.String;
            case SyntaxKind.NumericLiteralToken:
                return CodeClass.Number;
            case SyntaxKind.IdentifierToken:
                return Identifier(token);
            default:
                return CodeClass.Plain;
        }
    }

    static CodeClass Identifier(SyntaxToken token)
    {
        var parent = token.Parent;
        switch (parent)
        {
            case BaseTypeDeclarationSyntax or DelegateDeclarationSyntax or TypeParameterSyntax:
                return CodeClass.Type;
            case MethodDeclarationSyntax or LocalFunctionStatementSyntax or ConstructorDeclarationSyntax:
                return CodeClass.Method;
            case SimpleNameSyntax name:
                if (name is IdentifierNameSyntax idName && ContextualKeywords.Contains(token.ValueText) && IsContextualKeywordUse(idName))
                    return CodeClass.Keyword;
                if (IsInvoked(name)) return CodeClass.Method;
                if (name.Parent is AttributeSyntax) return CodeClass.Type;
                if (SyntaxFacts.IsInTypeOnlyContext(name) || name.Parent is ObjectCreationExpressionSyntax) return CodeClass.Type;
                // Static access such as BuiltInCategory.OST_Doors, UnitTypeId.SquareMeters, Math.Round(...)
                if (name.Parent is MemberAccessExpressionSyntax ma && ma.Expression == name && char.IsUpper(token.ValueText.FirstOrDefault()))
                    return CodeClass.Type;
                if (name.Parent is QualifiedNameSyntax q && q.Right == name && q.Parent is not QualifiedNameSyntax && q.Parent is not UsingDirectiveSyntax)
                    return CodeClass.Type;
                return CodeClass.Plain;
            default:
                return CodeClass.Plain;
        }
    }

    static bool IsInvoked(SimpleNameSyntax name) =>
        name.Parent is InvocationExpressionSyntax inv && inv.Expression == name ||
        name.Parent is MemberAccessExpressionSyntax { Parent: InvocationExpressionSyntax } ma && ma.Name == name ||
        name.Parent is MemberBindingExpressionSyntax { Parent: InvocationExpressionSyntax };

    static bool IsContextualKeywordUse(IdentifierNameSyntax name) => name.Identifier.ValueText switch
    {
        "var" or "dynamic" => SyntaxFacts.IsInTypeOnlyContext(name),
        "nameof" => name.Parent is InvocationExpressionSyntax,
        _ => false,
    };
}
