using System.Net;

namespace Scrinium.Core.Search;

/// <summary>
/// The search index couldn't take an update now (ISSUE-21): it is unreachable, too slow to answer or overloaded. It says
/// nothing against the update itself, unlike any other <see cref="HttpRequestException"/>.
/// </summary>
public sealed class SearchUnavailableException : HttpRequestException
{
  /// <summary>Creates the exception.</summary>
  public SearchUnavailableException()
  {
  }

  /// <summary>Creates the exception with a message.</summary>
  public SearchUnavailableException(string message)
    : base(message)
  {
  }

  /// <summary>Creates the exception with a message and its cause.</summary>
  public SearchUnavailableException(string message, Exception? innerException)
    : base(message, innerException)
  {
  }

  /// <summary>Creates the exception with a message, its cause and the status the index answered.</summary>
  public SearchUnavailableException(string message, Exception? innerException, HttpStatusCode statusCode)
    : base(message, innerException, statusCode)
  {
  }

  /// <summary><c>true</c> when the index answered 429: it is overloaded or its disk is full, whatever it is sent.</summary>
  public bool IsOverloaded => StatusCode == HttpStatusCode.TooManyRequests;
}