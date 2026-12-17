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
  }
}