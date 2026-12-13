using System.Threading;
using System.Threading.Tasks;
using Squirix.Analyzers.UnitTests.Support;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Squirix.Analyzers.UnitTests;

public sealed class SimplifyIfReturnAnalyzerTests
{
    private const string RuleId = "SQR0026";

    [Test]
    public async Task AllowsNullWithUserDefinedConversion(CancellationToken cancellationToken)
    {
        const string source = """
                              #nullable enable
                              class A { }

                              class B
                              {
                                  public static implicit operator B(A? value) => new B();

                                  B? NullFirst(bool condition)
                                  {
                                      if (condition)
                                          return null;

                                      return new A();
                                  }

                                  B? NullLast(bool condition)
                                  {
                                      if (condition)
                                          return new A();

                                      return null;
                                  }
                              }
                              """;

        var diagnostics = await AnalyzerRunner.RunAsync(new SimplifyIfReturnAnalyzer(), source, cancellationToken);

        _ = await Assert.That(diagnostics).IsEmpty();
    }

    [Test]
    public async Task FlagsUnbracedIfReturnFollowedByReturn(CancellationToken cancellationToken)
    {
        const string source = """
                              class C
                              {
                                  string? M(string? value)
                                  {
                                      if (value == null)
                                          return null;

                                      return value.Length == 0 ? string.Empty : value;
                                  }
                              }
                              """;

        var diagnostics = await AnalyzerRunner.RunAsync(new SimplifyIfReturnAnalyzer(), source, cancellationToken);

        var diagnostic = await Assert.That(diagnostics).HasSingleItem();
        _ = await Assert.That(diagnostic.Id).IsEqualTo(RuleId);
    }

    [Test]
    public async Task FlagsBracedSingleReturnFollowedByReturn(CancellationToken cancellationToken)
    {
        const string source = """
                              class C
                              {
                                  int M(int value)
                                  {
                                      if (value < 0)
                                      {
                                          return -1;
                                      }

                                      return value;
                                  }
                              }
                              """;

        var diagnostics = await AnalyzerRunner.RunAsync(new SimplifyIfReturnAnalyzer(), source, cancellationToken);

        var diagnostic = await Assert.That(diagnostics).HasSingleItem();
        _ = await Assert.That(diagnostic.Id).IsEqualTo(RuleId);
    }

    [Test]
    public async Task AllowsIfWithElse(CancellationToken cancellationToken)
    {
        const string source = """
                              class C
                              {
                                  int M(int value)
                                  {
                                      if (value < 0)
                                          return -1;
                                      else
                                          return 0;

                                      return value;
                                  }
                              }
                              """;

        var diagnostics = await AnalyzerRunner.RunAsync(new SimplifyIfReturnAnalyzer(), source, cancellationToken);

        _ = await Assert.That(diagnostics).IsEmpty();
    }

    [Test]
    public async Task AllowsIfBodyWithMultipleStatements(CancellationToken cancellationToken)
    {
        const string source = """
                              class C
                              {
                                  int M(int value)
                                  {
                                      if (value < 0)
                                      {
                                          Log();
                                          return -1;
                                      }

                                      return value;
                                  }

                                  void Log()
                                  {
                                  }
                              }
                              """;

        var diagnostics = await AnalyzerRunner.RunAsync(new SimplifyIfReturnAnalyzer(), source, cancellationToken);

        _ = await Assert.That(diagnostics).IsEmpty();
    }

    [Test]
    public async Task AllowsIfReturnWithoutTrailingReturn(CancellationToken cancellationToken)
    {
        const string source = """
                              class C
                              {
                                  int M(int value)
                                  {
                                      if (value < 0)
                                          return -1;

                                      value++;
                                      return value;
                                  }
                              }
                              """;

        var diagnostics = await AnalyzerRunner.RunAsync(new SimplifyIfReturnAnalyzer(), source, cancellationToken);

        _ = await Assert.That(diagnostics).IsEmpty();
    }

    [Test]
    public async Task AllowsVoidReturns(CancellationToken cancellationToken)
    {
        const string source = """
                              class C
                              {
                                  void M(int value)
                                  {
                                      if (value < 0)
                                          return;

                                      return;
                                  }
                              }
                              """;

        var diagnostics = await AnalyzerRunner.RunAsync(new SimplifyIfReturnAnalyzer(), source, cancellationToken);

        _ = await Assert.That(diagnostics).IsEmpty();
    }

    [Test]
    public async Task FlagsIfReturnFollowedByThrow(CancellationToken cancellationToken)
    {
        const string source = """
                              class C
                              {
                                  string M(string? value)
                                  {
                                      if (value == null)
                                          return string.Empty;

                                      throw new System.ArgumentException("Unsupported.", nameof(value));
                                  }
                              }
                              """;

        var diagnostics = await AnalyzerRunner.RunAsync(new SimplifyIfReturnAnalyzer(), source, cancellationToken);

        var diagnostic = await Assert.That(diagnostics).HasSingleItem();
        _ = await Assert.That(diagnostic.Id).IsEqualTo(RuleId);
    }

    [Test]
    public async Task FlagsIfThrowFollowedByReturn(CancellationToken cancellationToken)
    {
        const string source = """
                              class C
                              {
                                  string M(string? value)
                                  {
                                      if (value == null)
                                          throw new System.ArgumentNullException(nameof(value));

                                      return value;
                                  }
                              }
                              """;

        var diagnostics = await AnalyzerRunner.RunAsync(new SimplifyIfReturnAnalyzer(), source, cancellationToken);

        var diagnostic = await Assert.That(diagnostics).HasSingleItem();
        _ = await Assert.That(diagnostic.Id).IsEqualTo(RuleId);
    }

    [Test]
    public async Task AllowsThrowFollowedByThrow(CancellationToken cancellationToken)
    {
        const string source = """
                              class C
                              {
                                  void M(string? value)
                                  {
                                      if (value == null)
                                          throw new System.ArgumentNullException(nameof(value));

                                      throw new System.ArgumentException("Unsupported.", nameof(value));
                                  }
                              }
                              """;

        var diagnostics = await AnalyzerRunner.RunAsync(new SimplifyIfReturnAnalyzer(), source, cancellationToken);

        _ = await Assert.That(diagnostics).IsEmpty();
    }

    [Test]
    public async Task AllowsRefReturns(CancellationToken cancellationToken)
    {
        const string source = """
                              class C
                              {
                                  private int[] _data = new int[1];

                                  public ref int GetItem(int index)
                                  {
                                      if (index < 0)
                                          return ref _data[0];

                                      return ref _data[index];
                                  }
                              }
                              """;

        var diagnostics = await AnalyzerRunner.RunAsync(new SimplifyIfReturnAnalyzer(), source, cancellationToken);

        _ = await Assert.That(diagnostics).IsEmpty();
    }

    [Test]
    public async Task AllowsIntAndLongReturnsIntoObject(CancellationToken cancellationToken)
    {
        const string source = """
                              class C
                              {
                                  object M(bool c)
                                  {
                                      if (c)
                                          return 1;

                                      return 2L;
                                  }
                              }
                              """;

        var diagnostics = await AnalyzerRunner.RunAsync(new SimplifyIfReturnAnalyzer(), source, cancellationToken);

        _ = await Assert.That(diagnostics).IsEmpty();
    }

    [Test]
    public async Task AllowsIntAndDoubleReturns(CancellationToken cancellationToken)
    {
        const string source = """
                              class C
                              {
                                  double M(bool c)
                                  {
                                      if (c)
                                          return 1;

                                      return 2.5;
                                  }
                              }
                              """;

        var diagnostics = await AnalyzerRunner.RunAsync(new SimplifyIfReturnAnalyzer(), source, cancellationToken);

        _ = await Assert.That(diagnostics).IsEmpty();
    }

    [Test]
    public async Task AllowsIntAndStringReturnsIntoObject(CancellationToken cancellationToken)
    {
        const string source = """
                              class C
                              {
                                  object M(bool c)
                                  {
                                      if (c)
                                          return 1;

                                      return "a";
                                  }
                              }
                              """;

        var diagnostics = await AnalyzerRunner.RunAsync(new SimplifyIfReturnAnalyzer(), source, cancellationToken);

        _ = await Assert.That(diagnostics).IsEmpty();
    }

    [Test]
    public async Task FlagsSameTypeStringReturns(CancellationToken cancellationToken)
    {
        const string source = """
                              class C
                              {
                                  string M(bool c)
                                  {
                                      if (c)
                                          return "a";

                                      return "b";
                                  }
                              }
                              """;

        var diagnostics = await AnalyzerRunner.RunAsync(new SimplifyIfReturnAnalyzer(), source, cancellationToken);

        var diagnostic = await Assert.That(diagnostics).HasSingleItem();
        _ = await Assert.That(diagnostic.Id).IsEqualTo(RuleId);
    }

    [Test]
    public async Task FlagsSameTypeBoolReturns(CancellationToken cancellationToken)
    {
        const string source = """
                              class C
                              {
                                  bool M(bool c, bool d)
                                  {
                                      if (c)
                                          return d;

                                      return false;
                                  }
                              }
                              """;

        var diagnostics = await AnalyzerRunner.RunAsync(new SimplifyIfReturnAnalyzer(), source, cancellationToken);

        var diagnostic = await Assert.That(diagnostics).HasSingleItem();
        _ = await Assert.That(diagnostic.Id).IsEqualTo(RuleId);
    }

    [Test]
    public async Task AllowsDerivedAndBaseReturns(CancellationToken cancellationToken)
    {
        const string source = """
                              class C
                              {
                                  class Base
                                  {
                                  }

                                  class Derived : Base
                                  {
                                  }

                                  Base M(bool c, Base b, Derived d)
                                  {
                                      if (c)
                                          return d;

                                      return b;
                                  }
                              }
                              """;

        var diagnostics = await AnalyzerRunner.RunAsync(new SimplifyIfReturnAnalyzer(), source, cancellationToken);

        _ = await Assert.That(diagnostics).IsEmpty();
    }

    [Test]
    public async Task FlagsNullAndNullableValueReturns(CancellationToken cancellationToken)
    {
        const string source = """
                              class C
                              {
                                  int? M(bool c, int? v)
                                  {
                                      if (c)
                                          return null;

                                      return v;
                                  }
                              }
                              """;

        var diagnostics = await AnalyzerRunner.RunAsync(new SimplifyIfReturnAnalyzer(), source, cancellationToken);

        var diagnostic = await Assert.That(diagnostics).HasSingleItem();
        _ = await Assert.That(diagnostic.Id).IsEqualTo(RuleId);
    }

    [Test]
    public async Task AllowsNullAndValueTypeReturns(CancellationToken cancellationToken)
    {
        const string source = """
                              class C
                              {
                                  object? M(bool c, int v)
                                  {
                                      if (c)
                                          return null;

                                      return v;
                                  }
                              }
                              """;

        var diagnostics = await AnalyzerRunner.RunAsync(new SimplifyIfReturnAnalyzer(), source, cancellationToken);

        _ = await Assert.That(diagnostics).IsEmpty();
    }

    [Test]
    public async Task AllowsTargetTypedNewReturns(CancellationToken cancellationToken)
    {
        const string source = """
                              class C
                              {
                                  System.Text.StringBuilder M(bool c)
                                  {
                                      if (c)
                                          return new();

                                      return new();
                                  }
                              }
                              """;

        var diagnostics = await AnalyzerRunner.RunAsync(new SimplifyIfReturnAnalyzer(), source, cancellationToken);

        _ = await Assert.That(diagnostics).IsEmpty();
    }

    [Test]
    public async Task AllowsDefaultLiteralReturns(CancellationToken cancellationToken)
    {
        const string source = """
                              class C
                              {
                                  int M(bool c)
                                  {
                                      if (c)
                                          return default;

                                      return 1;
                                  }
                              }
                              """;

        var diagnostics = await AnalyzerRunner.RunAsync(new SimplifyIfReturnAnalyzer(), source, cancellationToken);

        _ = await Assert.That(diagnostics).IsEmpty();
    }
}
