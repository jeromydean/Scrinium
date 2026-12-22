namespace Scrinium.DocumentGenerator.Tests;

/// <summary>
/// Tests that change process-wide state (Bogus's clock, the current culture) run in this collection, never in
/// parallel with other tests.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ProcessWideState
{
  /// <summary>The collection's name.</summary>
  public const string Name = "Process-wide state";
}