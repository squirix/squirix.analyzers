using System;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Squirix.Analyzers;

/// <summary>
/// Flags <c language="csharp">if</c> guards that check <c language="csharp">string.IsNullOrWhiteSpace</c> or
/// <c language="csharp">string.IsNullOrEmpty</c> and throw <c language="csharp">ArgumentException</c>, which read
/// more clearly as <c language="csharp">ArgumentException.ThrowIfNullOrWhiteSpace</c> or
/// <c language="csharp">ArgumentException.ThrowIfNullOrEmpty</c> (SQR0021). Only guards that throw a plain
/// <c language="csharp">ArgumentException</c> are considered; other exception types carry different semantics and
/// <c language="csharp">switch</c> arms cannot use a throw helper.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class UseArgumentExceptionThrowHelperAnalyzer : DiagnosticAnalyzer
{
    private const string DiagnosticId = "SQR0021";

    private static readonly LocalizableString Description = "Guards that check string.IsNullOrWhiteSpace or string.IsNullOrEmpty and throw ArgumentException read more " +
                                                            "clearly as ArgumentException.ThrowIfNullOrWhiteSpace or ArgumentException.ThrowIfNullOrEmpty. The helper " +
                                                            "keeps the throwing path out of the caller, which keeps the caller small and inlineable.";

    private static readonly LocalizableString MessageFormat = "Use '{0}' instead of an 'if' check with 'throw'{1}";

    private static readonly LocalizableString Title = "Prefer ArgumentException throw helpers over manual guards";

    private static readonly DiagnosticDescriptor Rule = new(DiagnosticId, Title, MessageFormat, "Usage", DiagnosticSeverity.Info, true, Description, HelpLinks.For(DiagnosticId));

    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = [Rule];

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        if (context == null)
            throw new ArgumentNullException(nameof(context));

        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxNodeAction(AnalyzeIfStatement, SyntaxKind.IfStatement);
    }

    private static void AnalyzeIfStatement(SyntaxNodeAnalysisContext context)
    {
        var ifStatement = (IfStatementSyntax)context.Node;

        // No else clause: a guard must be a lone 'if'.
        if (ifStatement.Else != null)
            return;

        var helperName = GetThrowHelperName(context, ifStatement.Condition);
        if (helperName == null)
            return;

        if (!ThrowsPlainArgumentException(context, ifStatement.Statement, ifStatement.Condition, helperName, out var explicitName))
            return;

        // The helper names the parameter after the text of its argument. Where the guard throws another name, as with
        // 'options.Name' and nameof(options.Name), the name has to be passed to keep it.
        var advice = explicitName == null ? string.Empty : $"; pass '{explicitName.NormalizeWhitespace()}' as the second argument to keep the parameter name";
        context.ReportDiagnostic(Diagnostic.Create(Rule, ifStatement.IfKeyword.GetLocation(), $"ArgumentException.{helperName}", advice));
    }

    private static string? GetParamNameValue(ExpressionSyntax expression)
    {
        return expression switch
        {
            // nameof(x) / nameof(Foo.Bar)
            InvocationExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.ValueText: "nameof" }, ArgumentList.Arguments.Count: 1 } syntax => GetSimpleName(
                syntax.ArgumentList.Arguments[0].Expression),
            // "name" literal
            LiteralExpressionSyntax literal when literal.IsKind(SyntaxKind.StringLiteralExpression) => literal.Token.ValueText,
            _ => null,
        };
    }

    private static string? GetSimpleName(ExpressionSyntax expression)
    {
        return expression switch
        {
            IdentifierNameSyntax identifier => identifier.Identifier.ValueText,
            MemberAccessExpressionSyntax memberAccess => memberAccess.Name.Identifier.ValueText,
            _ => null,
        };
    }

    private static string? GetThrowHelperName(in SyntaxNodeAnalysisContext context, ExpressionSyntax condition)
    {
        // Resolve semantically so unrelated 'IsNullOrEmpty' helpers, extension methods,
        // and 'using static' imports of non-string types are not flagged. This also
        // handles 'string', 'String', 'System.String', 'global::System.String', and aliases.
        return condition is InvocationExpressionSyntax invocation
            && invocation.ArgumentList.Arguments.Count == 1
            && context.SemanticModel.GetSymbolInfo(invocation, context.CancellationToken).Symbol is IMethodSymbol method
            && method.ContainingType?.SpecialType == SpecialType.System_String
            ? method.Name switch
            {
                "IsNullOrWhiteSpace" => "ThrowIfNullOrWhiteSpace",
                "IsNullOrEmpty" => "ThrowIfNullOrEmpty",
                _ => null,
            }
            : null;
    }

    private static bool ThrowsPlainArgumentException(in SyntaxNodeAnalysisContext context, StatementSyntax statement, ExpressionSyntax condition, string helperName,
        out ExpressionSyntax? explicitName)
    {
        explicitName = null;
        ThrowStatementSyntax? throwStatement;
        switch (statement)
        {
            case BlockSyntax block:
            {
                if (block.Statements.Count != 1 || block.Statements[0] is not ThrowStatementSyntax single)
                    return false;

                throwStatement = single;
                break;
            }
            case ThrowStatementSyntax direct:
                throwStatement = direct;
                break;
            default:
                return false;
        }

        if (throwStatement.Expression is not ObjectCreationExpressionSyntax creation)
            return false;

        // Resolve semantically so 'global::System.ArgumentException' is recognized and a
        // user-defined 'ArgumentException' in another namespace is not. Exactly
        // 'System.ArgumentException'; ArgumentNullException and
        // ArgumentOutOfRangeException have their own helpers and semantics.
        if (context.SemanticModel.GetSymbolInfo(creation, context.CancellationToken).Symbol is not IMethodSymbol constructor)
            return false;

        var containingType = constructor.ContainingType;
        if (containingType?.Name != "ArgumentException" || containingType.ContainingNamespace?.ToDisplayString() != "System")
            return false;

        if (!AnalyzerHelpers.HasThrowHelper(containingType, helperName, SpecialType.System_String))
            return false;

        // The thrown ParamName must match the guarded variable; otherwise replacing the
        // guard with ThrowIfNullOrEmpty/ThrowIfNullOrWhiteSpace would change ParamName.
        if (condition is not InvocationExpressionSyntax syntax || syntax.ArgumentList.Arguments.Count != 1 || constructor.Parameters.Length < 2)
            return true;

        // Bind arguments to constructor parameters so named and reordered arguments are matched by
        // parameter, not by position.
        if (context.SemanticModel.GetOperation(creation, context.CancellationToken) is not IObjectCreationOperation operation)
            return true;

        ExpressionSyntax? paramNameExpression = null;
        foreach (var argument in operation.Arguments)
        {
            if (argument.Parameter?.Name != "paramName" || argument.Value.Syntax is not ExpressionSyntax expression)
                continue;
            paramNameExpression = expression;
            break;
        }

        if (paramNameExpression == null)
            return true;
        var guarded = syntax.ArgumentList.Arguments[0].Expression;
        var guardedName = GetSimpleName(guarded);
        var thrownName = GetParamNameValue(paramNameExpression);
        if (guardedName != null && thrownName != null && !string.Equals(guardedName, thrownName, StringComparison.Ordinal))
            return false;

        // A constant gives the thrown name as well, though only for the advice: the guards that are reported stay the same.
        thrownName ??= context.SemanticModel.GetConstantValue(paramNameExpression, context.CancellationToken).Value as string;
        if (thrownName != null && !string.Equals(GetCallerExpressionText(guarded), thrownName, StringComparison.Ordinal))
            explicitName = paramNameExpression;

        return true;
    }

    /// <summary>Returns the text the compiler captures for an argument as its caller expression: parentheses and the null-forgiving operator around it are left out.</summary>
    private static string GetCallerExpressionText(ExpressionSyntax expression)
    {
        while (true)
        {
            switch (expression)
            {
                case ParenthesizedExpressionSyntax parenthesized:
                    expression = parenthesized.Expression;
                    continue;
                case PostfixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.SuppressNullableWarningExpression } suppression:
                    expression = suppression.Operand;
                    continue;
                default:
                    return expression.ToString();
            }
        }
    }
}
