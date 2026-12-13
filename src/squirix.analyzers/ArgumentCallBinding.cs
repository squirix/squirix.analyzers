using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Squirix.Analyzers;

internal static class ArgumentCallBinding
{
    public static bool RemainsBoundToMethod(SemanticModel model, SyntaxNode original, ExpressionSyntax rewrittenCall, IMethodSymbol method)
    {
        var call = WithoutConditionalAccess(original, rewrittenCall);
        // Roslyn cannot bind a detached member or element binding.
        if (GetLeadingBinding(call) != null)
            return false;

        var speculative = model.GetSpeculativeSymbolInfo(original.SpanStart, call, SpeculativeBindingOption.BindAsExpression);
        return speculative.Symbol is IMethodSymbol speculativeMethod && SymbolEqualityComparer.Default.Equals(speculativeMethod, method);
    }

    /// <summary>
    /// Returns the <c language="csharp">.Name</c> or <c language="csharp">[index]</c> a call chain starts from when it
    /// continues a conditional access, as in the <c language="csharp">.Foo</c> of <c language="csharp">c?.Foo(1)</c>.
    /// </summary>
    private static ExpressionSyntax? GetLeadingBinding(ExpressionSyntax? expression)
    {
        while (true)
        {
            switch (expression)
            {
                case MemberBindingExpressionSyntax or ElementBindingExpressionSyntax:
                    return expression;
                case InvocationExpressionSyntax invocation:
                    expression = invocation.Expression;
                    break;
                case MemberAccessExpressionSyntax access:
                    expression = access.Expression;
                    break;
                case ElementAccessExpressionSyntax element:
                    expression = element.Expression;
                    break;
                case ParenthesizedExpressionSyntax parenthesized:
                    expression = parenthesized.Expression;
                    break;
                case PostfixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.SuppressNullableWarningExpression } suppression:
                    expression = suppression.Operand;
                    break;
                default:
                    return null;
            }
        }
    }

    /// <summary>
    /// Rewrites a call that follows <c language="csharp">?.</c> into a plain one on the same receiver, as in
    /// <c language="csharp">c?.Foo(1)</c> to <c language="csharp">(c).Foo(1)</c>: a call cut out of its conditional access
    /// cannot be bound on its own. A call that follows no <c language="csharp">?.</c> is returned as it is.
    /// </summary>
    private static ExpressionSyntax WithoutConditionalAccess(SyntaxNode original, ExpressionSyntax call)
    {
        var anchor = original;
        for (var parent = original.Parent; parent != null; parent = parent.Parent)
        {
            if (parent is not ConditionalAccessExpressionSyntax conditional || !conditional.WhenNotNull.Span.Contains(anchor.Span))
                continue;

            var binding = GetLeadingBinding(call);
            if (binding == null)
                break;

            var receiver = SyntaxFactory.ParenthesizedExpression(conditional.Expression.WithoutTrivia());
            ExpressionSyntax access = binding is MemberBindingExpressionSyntax member
                ? SyntaxFactory.MemberAccessExpression(SyntaxKind.SimpleMemberAccessExpression, receiver, member.Name)
                : SyntaxFactory.ElementAccessExpression(receiver, ((ElementBindingExpressionSyntax)binding).ArgumentList);

            call = call.ReplaceNode(binding, access);
            anchor = conditional;
        }

        return call;
    }
}
