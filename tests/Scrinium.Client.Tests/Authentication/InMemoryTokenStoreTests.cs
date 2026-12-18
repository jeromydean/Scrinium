using Microsoft.Extensions.Time.Testing;
using Scrinium.Client.Authentication;

namespace Scrinium.Client.Tests.Authentication;

public class InMemoryTokenStoreTests
{
  [Fact]
  public void Current_NothingSaved_IsNull()
  {
    Assert.Null(new InMemoryTokenStore(new FakeTimeProvider()).Current);
  }

  [Fact]
  public void Current_BeforeExpiry_ReturnsTheSession()
  {
    FakeTimeProvider time = new();
    InMemoryTokenStore store = new(time);
    TokenSession session = new("access", time.GetUtcNow().AddMinutes(5), "devuser");
    store.Save(session);

    time.Advance(TimeSpan.FromMinutes(5) - TimeSpan.FromSeconds(1));

    Assert.Same(session, store.Current);
  }

  [Fact]
  public void Current_AtExpiry_IsNull()
  {
    FakeTimeProvider time = new();
    InMemoryTokenStore store = new(time);
    store.Save(new TokenSession("access", time.GetUtcNow().AddMinutes(5), "devuser"));

    time.Advance(TimeSpan.FromMinutes(5));

    Assert.Null(store.Current);
  }

  [Fact]
  public void Current_ExpiredWithRefreshToken_ReturnsTheSession()
  {
    FakeTimeProvider time = new();
    InMemoryTokenStore store = new(time);
    TokenSession session = new("access", time.GetUtcNow().AddMinutes(5), "devuser", "refresh");
    store.Save(session);

    time.Advance(TimeSpan.FromHours(1));

    Assert.Same(session, store.Current);
  }

  [Fact]
  public void Replace_StoredSession_ReplacesIt()
  {
    InMemoryTokenStore store = new(new FakeTimeProvider());
    TokenSession first = new("access-1", null, "devuser", "refresh-1");
    TokenSession second = new("access-2", null, "devuser", "refresh-2");
    store.Save(first);

    bool replaced = store.Replace(first, second);

    Assert.True(replaced);
    Assert.Same(second, store.Current);
  }

  [Fact]
  public void Replace_WithNull_ClearsTheSession()
  {
    InMemoryTokenStore store = new(new FakeTimeProvider());
    TokenSession session = new("access", null, "devuser", "refresh");
    store.Save(session);

    Assert.True(store.Replace(session, null));
    Assert.Null(store.Current);
  }

  [Fact]
  public void Replace_AnotherSessionSaved_LeavesItAndReturnsFalse()
  {
    InMemoryTokenStore store = new(new FakeTimeProvider());
    TokenSession old = new("access-1", null, "devuser", "refresh-1");
    TokenSession newer = new("access-2", null, "devadmin", "refresh-2");
    store.Save(old);
    store.Save(newer);

    bool replaced = store.Replace(old, new TokenSession("access-3", null, "devuser", "refresh-3"));

    Assert.False(replaced);
    Assert.Same(newer, store.Current);
  }

  [Fact]
  public void Replace_Cleared_StaysClearedAndReturnsFalse()
  {
    InMemoryTokenStore store = new(new FakeTimeProvider());
    TokenSession session = new("access", null, "devuser", "refresh");
    store.Save(session);
    store.Clear();

    Assert.False(store.Replace(session, new TokenSession("access-2", null, "devuser", "refresh-2")));
    Assert.Null(store.Current);
  }

  [Fact]
  public void Current_NoExpiry_IsKept()
  {
    FakeTimeProvider time = new();
    InMemoryTokenStore store = new(time);
    store.Save(new TokenSession("access", null, null));

    time.Advance(TimeSpan.FromDays(30));

    Assert.NotNull(store.Current);
  }

  [Fact]
  public void Clear_AfterSave_RemovesTheSession()
  {
    InMemoryTokenStore store = new(new FakeTimeProvider());
    store.Save(new TokenSession("access", null, "devuser"));

    store.Clear();

    Assert.Null(store.Current);
  }

  [Fact]
  public void SaveAndConstructor_Null_ThrowArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => new InMemoryTokenStore(null!)); // null! tests the guard.
    Assert.Throws<ArgumentNullException>(() => new InMemoryTokenStore(new FakeTimeProvider()).Save(null!)); // null! tests the guard.
    Assert.Throws<ArgumentNullException>(() => new InMemoryTokenStore(new FakeTimeProvider()).Replace(null!, null)); // null! tests the guard.
  }
}