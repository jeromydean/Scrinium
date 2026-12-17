namespace Scrinium.Client.Authentication;

/// <summary>A sign-in failed. The message is one English sentence that can be shown to the user.</summary>
public sealed class SignInException : Exception
{
  public SignInException()
  {
  }

  public SignInException(string message)
    : base(message)
  {
  }

  public SignInException(string message, Exception innerException)
    : base(message, innerException)
  {
  }
}