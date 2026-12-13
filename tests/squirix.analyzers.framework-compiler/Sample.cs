namespace Squirix.Analyzers.FrameworkCompiler;

/// <summary>
/// Triggers SQR0025 and SQR0009 in the "Framework compiler" CI job. The file belongs to no project.
/// </summary>
public static class Sample
{
    /// <summary>Returns a number although the name promises a Boolean result.</summary>
    public static int TryGet() => 0;

    /// <summary>Exercises overload binding for a named argument in a conditional call.</summary>
    public static int? ConditionalCall(string receiver) => receiver?.Substring(startIndex: 1).Length;
}
