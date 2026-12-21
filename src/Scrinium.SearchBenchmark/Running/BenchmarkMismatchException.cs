namespace Scrinium.SearchBenchmark.Running;

/// <summary>A variant returned a different hit count than the generator says the user may see.</summary>
public sealed class BenchmarkMismatchException : Exception
{
  /// <summary>Creates the exception.</summary>
  public BenchmarkMismatchException()
  {
  }

  /// <summary>Creates the exception with a message.</summary>
  public BenchmarkMismatchException(string message)
    : base(message)
  {
  }

  /// <summary>Creates the exception with a message and a cause.</summary>
  public BenchmarkMismatchException(string message, Exception innerException)
    : base(message, innerException)
  {
  }
}