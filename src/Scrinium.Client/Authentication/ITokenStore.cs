namespace Scrinium.Client.Authentication;

/// <summary>Holds the signed-in user's token while the app runs.</summary>
public interface ITokenStore
{
  /// <summary>The current session, or <c>null</c> when there is none or its token has expired.</summary>
  TokenSession? Current { get; }

  /// <summary>Replaces the current session.</summary>
  void Save(TokenSession session);

  /// <summary>Forgets the current session.</summary>
  void Clear();
}