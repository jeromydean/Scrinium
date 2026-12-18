using System.Net;

namespace Scrinium.Client.Api;

/// <summary>
/// An API call failed. The message is one English sentence that can be shown to the user.
/// </summary>
public sealed class ScriniumApiException : Exception
{
  public ScriniumApiException()
  {
  }

  public ScriniumApiException(string message)
    : base(message)
  {
  }

  public ScriniumApiException(string message, Exception innerException)
    : base(message, innerException)
  {
  }

  /// <param name="message">The sentence for the user.</param>
  /// <param name="statusCode">The API's status code, or <c>null</c> when it gave no answer.</param>
  /// <param name="innerException">The cause, if any.</param>
  public ScriniumApiException(string message, HttpStatusCode? statusCode, Exception? innerException = null)
    : base(message, innerException)
  {
    StatusCode = statusCode;
  }

  /// <summary>The API's status code, or <c>null</c> when it gave no answer.</summary>
  public HttpStatusCode? StatusCode { get; }
}