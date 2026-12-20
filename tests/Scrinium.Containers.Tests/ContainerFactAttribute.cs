using System.Runtime.CompilerServices;

namespace Scrinium.Containers.Tests;

/// <summary>
/// A test that needs a real service in a container. Skipped unless <see cref="ContainerTestSettings.Enabled"/>,
/// and limited to <see cref="DefaultTimeout"/> milliseconds unless the test sets <c>Timeout</c>, so a
/// hang fails instead of blocking the run (ISSUE-10).
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class ContainerFactAttribute : FactAttribute
{
  /// <summary>The default time limit of a container test, in milliseconds (the first test also waits for its container).</summary>
  public const int DefaultTimeout = 180_000;

  public ContainerFactAttribute([CallerFilePath] string? sourceFilePath = null, [CallerLineNumber] int sourceLineNumber = -1)
    : base(sourceFilePath, sourceLineNumber)
  {
    Skip = ContainerTestSettings.SkipReason;
    SkipType = typeof(ContainerTestSettings);
    SkipUnless = nameof(ContainerTestSettings.Enabled);
    Timeout = DefaultTimeout;
  }
}