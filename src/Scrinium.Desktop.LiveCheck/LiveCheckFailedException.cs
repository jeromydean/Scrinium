namespace Scrinium.Desktop.LiveCheck;

/// <summary>A live check found the client behaving differently from what it expects.</summary>
public sealed class LiveCheckFailedException : Exception
{
  public LiveCheckFailedException()
  {
  }

  public LiveCheckFailedException(string message)
    : base(message)
  {
  }

  public LiveCheckFailedException(string message, Exception innerException)
    : base(message, innerException)
  {
  }
}