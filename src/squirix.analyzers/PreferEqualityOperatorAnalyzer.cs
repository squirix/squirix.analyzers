using System;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Squirix.Analyzers;

/// <summary>
/// Prefers the '==' / '!=' operators over 'is' / 'is not' patterns for null checks and
/// constant-value comparisons (SQR0012-SQR0014). Reverses the Meziantou rules MA0142,
/// MA0148, and MA0149.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class PreferEqualityOperatorAnalyzer : DiagnosticAnalyzer
{
    private const string Category = "Style";
    private const string IsConstantRuleId = "SQR0013";
    private const string IsNotConstantRuleId = "SQR0014";
    private const string NullCheckRuleId = "SQR0012";

    private static readonly LocalizableString IsConstantDescription = "Constant-value comparison reads more clearly with the '==' operator.";

    private static readonly LocalizableString IsConstantMessage = "Use '==' instead of 'is' to compare against a constant value";

    private static readonly LocalizableString IsConstantTitle = "Prefer '==' over 'is' for constant values";
    private static readonly LocalizableString IsNotConstantDescription = "Constant-value inequality reads more clearly with the '!=' operator.";
    private static readonly LocalizableString IsNotConstantMessage = "Use '!=' instead of 'is not' to compare against a constant value";
    private static readonly LocalizableString IsNotConstantTitle = "Prefer '!=' over 'is not' for constant values";

    private static readonly LocalizableString NullCheckDescription =
        "Null checks read more clearly with the equality operators; prefer 'x == null' and 'x != null' over 'x is null' and 'x is not null'.";

    private static readonly LocalizableString NullCheckMessage = "Use '{0}' instead of '{1}' for the null check";
    private static readonly LocalizableString NullCheckTitle = "Prefer '==' / '!=' over 'is' / 'is not' for null checks";

    private static readonly DiagnosticDescriptor NullCheckRule = new(NullCheckRuleId, NullCheckTitle, NullCheckMessage, Category, DiagnosticSeverity.Info, true,
        NullCheckDescription, HelpLinks.For(NullCheckRuleId));

    private static readonly DiagnosticDescriptor IsConstantRule = new(IsConstantRuleId, IsConstantTitle, IsConstantMessage, Category, DiagnosticSeverity.Info, true,
        IsConstantDescription, HelpLinks.For(IsConstantRuleId));

    private static readonly DiagnosticDescriptor IsNotConstantRule = new(IsNotConstantRuleId, IsNotConstantTitle, IsNotConstantMessage, Category, DiagnosticSeverity.Info, true,
        IsNotConstantDescription, HelpLinks.For(IsNotConstantRuleId));

    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = [NullCheckRule, IsConstantRule, IsNotConstantRule];

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        if (context == null)
            throw new ArgumentNullException(nameof(context));

        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxNodeAction(AnalyzeIsPattern, SyntaxKind.IsPatternExpression);
    }

    private static void AnalyzeIsPattern(SyntaxNodeAnalysisContext context)
    {
        if (context.Node is not IsPatternExpressionSyntax isPattern)
            return;

        switch (isPattern.Pattern)
        {
            case ConstantPatternSyntax constantPattern:
                ReportPattern(context, isPattern, constantPattern, false);
                break;
            case UnaryPatternSyntax unaryPattern when unaryPattern.IsKind(SyntaxKind.NotPattern):
                ReportPattern(context, isPattern, unaryPattern.Pattern, true);
                break;
            case BinaryPatternSyntax nested when nested.IsKind(SyntaxKind.OrPattern):
                ReportNullArms(context, isPattern, nested);
                break;
        }
    }

    private static bool CanUseEqualityOperator(in SyntaxNodeAnalysisContext context, ExpressionSyntax expression)
    {
        var type = context.SemanticModel.GetTypeInfo(expression, context.CancellationToken).Type;
        return type != null
            && (type.TypeKind == TypeKind.TypeParameter
                ? !type.IsValueType
                : type.SpecialType != SpecialType.System_Object && type.TypeKind != TypeKind.Dynamic);
    }

    private static bool HasEqualityConstraint(ITypeParameterSymbol parameter)
    {
        foreach (var constraint in parameter.ConstraintTypes)
        {
            if (constraint is ITypeParameterSymbol other && HasEqualityConstraint(other))
                return true;

            if (constraint.TypeKind != TypeKind.Interface)
                continue;

            if (DeclaresEquality(constraint))
                return true;

            foreach (var inherited in constraint.AllInterfaces)
            {
                if (DeclaresEquality(inherited))
                    return true;
            }
        }

        return false;

        static bool DeclaresEquality(ITypeSymbol type)
        {
            return type.GetMembers("op_Equality").Length > 0 || type.GetMembers("op_Inequality").Length > 0;
        }
    }

    private static bool IsBuiltInValueEqualityType(SpecialType specialType) =>
        specialType is SpecialType.System_Boolean
            or SpecialType.System_Char
            or SpecialType.System_SByte
            or SpecialType.System_Byte
            or SpecialType.System_Int16
            or SpecialType.System_UInt16
            or SpecialType.System_Int32
            or SpecialType.System_UInt32
            or SpecialType.System_Int64
            or SpecialType.System_UInt64
            or SpecialType.System_Single
            or SpecialType.System_Double
            or SpecialType.System_Decimal
            or SpecialType.System_String;

    private static bool IsNotANumber(object? value) => value is float.NaN or double.NaN;

    private static bool IsNullLiteral(ExpressionSyntax expression) => expression.IsKind(SyntaxKind.NullLiteralExpression);

    private static bool IsValueEqualityConstantComparison(in SyntaxNodeAnalysisContext context, ExpressionSyntax input, ExpressionSyntax constantExpression)
    {
        var inputType = context.SemanticModel.GetTypeInfo(input, context.CancellationToken).Type;
        var constantType = context.SemanticModel.GetTypeInfo(constantExpression, context.CancellationToken).Type;
        if (inputType == null || constantType == null)
            return false;

        if (inputType.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T && inputType is INamedTypeSymbol { TypeArguments.Length: 1 } nullable)
            inputType = nullable.TypeArguments[0];

        // Enum inputs qualify only when the constant is of the same enum; every other constant kind
        // (for example the literal 0) keeps its pattern form.
        return inputType.TypeKind == TypeKind.Enum
            ? SymbolEqualityComparer.Default.Equals(inputType, constantType)
            : IsBuiltInValueEqualityType(inputType.SpecialType) && IsBuiltInValueEqualityType(constantType.SpecialType);
    }

    private static void ReportNullArms(in SyntaxNodeAnalysisContext context, IsPatternExpressionSyntax isPattern, PatternSyntax pattern)
    {
        while (true)
        {
            switch (pattern)
            {
                case BinaryPatternSyntax nested when nested.IsKind(SyntaxKind.OrPattern):
                    ReportNullArms(context, isPattern, nested.Left);
                    pattern = nested.Right;
                    continue;
                case ParenthesizedPatternSyntax parenthesized:
                    pattern = parenthesized.Pattern;
                    continue;
                case ConstantPatternSyntax constantPattern when IsNullLiteral(constantPattern.Expression):
                    ReportPattern(context, isPattern, constantPattern, false);
                    break;
            }

            break;
        }
    }

    private static void ReportPattern(in SyntaxNodeAnalysisContext context, IsPatternExpressionSyntax isPattern, PatternSyntax pattern, bool negated)
    {
        if (pattern is not ConstantPatternSyntax constantPattern)
            return;

        if (IsNullLiteral(constantPattern.Expression))
        {
            if (!CanUseEqualityOperator(context, isPattern.Expression))
                return;

            if (!ResolvesToBuiltInNullOperator(context, isPattern, negated))
                return;

            context.ReportDiagnostic(Diagnostic.Create(NullCheckRule, pattern.GetLocation(), negated ? "!=" : "==", negated ? "is not null" : "is null"));
            return;
        }

        if (!CanUseEqualityOperator(context, isPattern.Expression))
            return;

        if (!IsValueEqualityConstantComparison(context, isPattern.Expression, constantPattern.Expression))
            return;

        var constant = context.SemanticModel.GetConstantValue(constantPattern.Expression, context.CancellationToken);
        if (!constant.HasValue)
            return;

        // Equality operators never match NaN, while constant patterns (C# 11+) do, so
        // 'x is float.NaN' / 'x is double.NaN' must keep their pattern-matching semantics.
        if (IsNotANumber(constant.Value))
            return;

        var rule = negated ? IsNotConstantRule : IsConstantRule;
        context.ReportDiagnostic(Diagnostic.Create(rule, pattern.GetLocation()));
    }

    private static bool ResolvesToBuiltInNullOperator(in SyntaxNodeAnalysisContext context, IsPatternExpressionSyntax pattern, bool negated)
    {
        var expression = pattern.Expression;
        var operandType = context.SemanticModel.GetTypeInfo(expression, context.CancellationToken).Type;
        if (operandType == null || operandType.TypeKind == TypeKind.Error)
            return false;

        // Keep checks with static interface operators in the constraint chain, even when speculative binding selects reference equality.
        if (operandType is ITypeParameterSymbol parameter && HasEqualityConstraint(parameter))
            return false;

        var comparison = SyntaxFactory.BinaryExpression(negated ? SyntaxKind.NotEqualsExpression : SyntaxKind.EqualsExpression,
            expression, SyntaxFactory.LiteralExpression(SyntaxKind.NullLiteralExpression));
        var symbol = context.SemanticModel.GetSpeculativeSymbolInfo(pattern.SpanStart, comparison, SpeculativeBindingOption.BindAsExpression).Symbol;

        return symbol is IMethodSymbol { Parameters.Length: 2 } method
            && (method.MethodKind == MethodKind.BuiltinOperator || method.ContainingType.SpecialType == SpecialType.System_String)
            && !context.SemanticModel.ClassifyConversion(expression, method.Parameters[0].Type).IsUserDefined;
    }
}
