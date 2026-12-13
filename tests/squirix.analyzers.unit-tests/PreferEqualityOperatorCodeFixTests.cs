using System;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Squirix.Analyzers.UnitTests.Support;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Squirix.Analyzers.UnitTests;

public sealed class PreferEqualityOperatorCodeFixTests
{
    [Test]
    public async Task KeepsRecordWithCustomEquals(CancellationToken cancellationToken)
    {
        const string source = """
                              #nullable enable
                              record R
                              {
                                  public virtual bool Equals(R? other) =>
                                      ReferenceEquals(other, null) ? throw new System.InvalidOperationException() : true;

                                  public override int GetHashCode() => 0;
                              }

                              class C
                              {
                                  static bool IsNull(R? value) => value is null;

                                  static bool IsNotNull(R? value) => value is not null;

                                  public static bool Check() => !IsNull(new R()) && IsNotNull(new R()) && IsNull(null) && !IsNotNull(null);
                              }
                              """;

        var fixedSource = await FixAsync(source, cancellationToken);

        _ = await Assert.That(fixedSource).IsEqualTo(source);
        _ = await Assert.That(RunNullChecks(source, cancellationToken)).IsTrue();
        _ = await Assert.That(RunNullChecks(fixedSource, cancellationToken)).IsTrue();
    }

    [Test]
    public async Task KeepsNullableWithCustomEquality(CancellationToken cancellationToken)
    {
        const string source = """
                              struct S
                              {
                                  public static bool operator ==(S? left, S? right) => true;

                                  public static bool operator !=(S? left, S? right) => false;

                                  public override bool Equals(object other) => false;

                                  public override int GetHashCode() => 0;
                              }

                              class C
                              {
                                  static bool IsNull(S? value) => value is null;

                                  static bool IsNotNull(S? value) => value is not null;

                                  public static bool Check() => !IsNull(new S()) && IsNotNull(new S()) && IsNull(null) && !IsNotNull(null);
                              }
                              """;

        var fixedSource = await FixAsync(source, cancellationToken);

        _ = await Assert.That(fixedSource).IsEqualTo(source);
        _ = await Assert.That(RunNullChecks(source, cancellationToken)).IsTrue();
        _ = await Assert.That(RunNullChecks(fixedSource, cancellationToken)).IsTrue();
    }

    [Test]
    public async Task PreservesBehaviorForBuiltInChecks(CancellationToken cancellationToken)
    {
        const string source = """
                              #nullable enable
                              class C
                              {
                                  static bool IsNull(int? value) => value is null;

                                  static bool IsNotNull(string? value) => value is not null;

                                  public static bool Check() => IsNull(null) && !IsNull(0) && IsNotNull("") && !IsNotNull(null);
                              }
                              """;

        var fixedSource = await FixAsync(source, cancellationToken);

        _ = await Assert.That(fixedSource).Contains("value == null");
        _ = await Assert.That(fixedSource).Contains("value != null");
        _ = await Assert.That(RunNullChecks(source, cancellationToken)).IsTrue();
        _ = await Assert.That(RunNullChecks(fixedSource, cancellationToken)).IsTrue();
    }

    [Test]
    public async Task FixAllRewritesBothForms(CancellationToken cancellationToken)
    {
        const string source = """
                              class C
                              {
                                  bool M(string first, string second) => first is null && second is not null && (first is null ? second : first) is not null;
                              }
                              """;

        const string expected = """
                                class C
                                {
                                    bool M(string first, string second) => first == null && second != null && (first == null ? second : first) != null;
                                }
                                """;

        var fixedSource = await CodeFixRunner.FixAllAsync(new PreferEqualityOperatorAnalyzer(), new PreferEqualityOperatorCodeFixProvider(), source, cancellationToken);

        _ = await Assert.That(fixedSource).IsEqualTo(expected);
    }

    [Test]
    public async Task KeepsCommentBetweenIsAndNot(CancellationToken cancellationToken)
    {
        const string source = """
                              class C
                              {
                                  bool M(string value) => value is /* keep */ not null;
                              }
                              """;

        const string expected = """
                                class C
                                {
                                    bool M(string value) => value != /* keep */ null;
                                }
                                """;

        _ = await Assert.That(await FixAsync(source, cancellationToken)).IsEqualTo(expected);
    }

    [Test]
    public async Task KeepsCommentsAroundTheCheck(CancellationToken cancellationToken)
    {
        const string source = """
                              class C
                              {
                                  bool M(string value) => /* before */ value is not null /* after */;
                              }
                              """;

        const string expected = """
                                class C
                                {
                                    bool M(string value) => /* before */ value != null /* after */;
                                }
                                """;

        _ = await Assert.That(await FixAsync(source, cancellationToken)).IsEqualTo(expected);
    }

    [Test]
    public async Task LeavesConstantPatternsAlone(CancellationToken cancellationToken)
    {
        const string source = """
                              class C
                              {
                                  bool M(int value) => value is 42;
                              }
                              """;

        _ = await Assert.That(await FixAsync(source, cancellationToken)).IsEqualTo(source);
    }

    [Test]
    public async Task LeavesNullArmOfOrPatternAlone(CancellationToken cancellationToken)
    {
        const string source = """
                              class C
                              {
                                  bool M(string value) => value is null or { Length: 0 };
                              }
                              """;

        _ = await Assert.That(await FixAsync(source, cancellationToken)).IsEqualTo(source);
    }

    [Test]
    public async Task ParenthesizesCheckUnderEqualityOperator(CancellationToken cancellationToken)
    {
        const string source = """
                              class C
                              {
                                  bool M(bool flag, string value) => flag == value is null;
                              }
                              """;

        const string expected = """
                                class C
                                {
                                    bool M(bool flag, string value) => flag == (value == null);
                                }
                                """;

        _ = await Assert.That(await FixAsync(source, cancellationToken)).IsEqualTo(expected);
    }

    [Test]
    public async Task ReplacesEveryCheckInLogicalExpression(CancellationToken cancellationToken)
    {
        const string source = """
                              class C
                              {
                                  bool M(string first, string second) => first is null && second is not null || !(first is not null);
                              }
                              """;

        const string expected = """
                                class C
                                {
                                    bool M(string first, string second) => first == null && second != null || !(first != null);
                                }
                                """;

        _ = await Assert.That(await FixAsync(source, cancellationToken)).IsEqualTo(expected);
    }

    [Test]
    public async Task ReplacesIsNotNullWithInequality(CancellationToken cancellationToken)
    {
        const string source = """
                              class C
                              {
                                  void M(string value)
                                  {
                                      if (value is not null)
                                          return;
                                  }
                              }
                              """;

        const string expected = """
                                class C
                                {
                                    void M(string value)
                                    {
                                        if (value != null)
                                            return;
                                    }
                                }
                                """;

        _ = await Assert.That(await FixAsync(source, cancellationToken)).IsEqualTo(expected);
    }

    [Test]
    public async Task ReplacesIsNullWithEquality(CancellationToken cancellationToken)
    {
        const string source = """
                              class C
                              {
                                  void M(int? value)
                                  {
                                      if (value is null)
                                          return;
                                  }
                              }
                              """;

        const string expected = """
                                class C
                                {
                                    void M(int? value)
                                    {
                                        if (value == null)
                                            return;
                                    }
                                }
                                """;

        _ = await Assert.That(await FixAsync(source, cancellationToken)).IsEqualTo(expected);
    }

    [Test]
    public async Task ParenthesizesWhereBindingDiffers(CancellationToken cancellationToken)
    {
        const string source = """
                              class C
                              {
                                  bool M(bool flag, object input, string first, string second, int? left, int? right) =>
                                      first is null == flag && input as string is null && left + right is not null && (first ?? second) is null;
                              }
                              """;

        const string expected = """
                                class C
                                {
                                    bool M(bool flag, object input, string first, string second, int? left, int? right) =>
                                        first == null == flag && input as string == null && left + right != null && (first ?? second) == null;
                                }
                                """;

        _ = await Assert.That(await FixAsync(source, cancellationToken)).IsEqualTo(expected);
    }

    [Test]
    public async Task ReplacesCheckOfMemberAccessAndInvocation(CancellationToken cancellationToken)
    {
        const string source = """
                              class C
                              {
                                  string? Field;

                                  string? Get() => Field;

                                  bool M(C other) => other.Field is null || other.Get() is not null;
                              }
                              """;

        const string expected = """
                                class C
                                {
                                    string? Field;

                                    string? Get() => Field;

                                    bool M(C other) => other.Field == null || other.Get() != null;
                                }
                                """;

        _ = await Assert.That(await FixAsync(source, cancellationToken)).IsEqualTo(expected);
    }

    private static Task<string> FixAsync(string source, CancellationToken cancellationToken) =>
        CodeFixRunner.ApplyAsync(new PreferEqualityOperatorAnalyzer(), new PreferEqualityOperatorCodeFixProvider(), source, cancellationToken);

    private static bool RunNullChecks(string source, CancellationToken cancellationToken)
    {
        var tree = CSharpSyntaxTree.ParseText(source, cancellationToken: cancellationToken);
        var compilation = CSharpCompilation.Create("NullChecks", [tree], AnalyzerRunner.RuntimeReferences,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var image = new MemoryStream();
        var result = compilation.Emit(image, cancellationToken: cancellationToken);
        return result.Success
            ? Assembly.Load(image.ToArray()).GetType("C")?.GetMethod("Check")?.Invoke(null, null) is true
            : throw new InvalidOperationException(string.Join(Environment.NewLine, result.Diagnostics));
    }
}
