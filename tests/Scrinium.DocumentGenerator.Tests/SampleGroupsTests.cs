using System.Text.Json;
using Scrinium.DocumentGenerator.Samples;

namespace Scrinium.DocumentGenerator.Tests;

public sealed class SampleGroupsTests
{
  private static readonly JsonElement Realm = ReadRealm();

  [Fact]
  public void All_EveryGroup_IsInTheDevRealmWithTheSameId()
  {
    Dictionary<string, string?> realm = Realm.GetProperty("groups").EnumerateArray()
      .ToDictionary(g => g.GetProperty("name").GetString() ?? string.Empty, g => g.GetProperty("id").GetString());

    Assert.All(SampleGroups.All, group => Assert.Equal(realm.GetValueOrDefault(group.Name), group.Id));
  }

  [Fact]
  public void All_EveryGroup_HasAUserOutsideTheDefaultGroup()
  {
    List<List<string?>> memberships = [.. Realm.GetProperty("users").EnumerateArray()
      .Where(u => u.TryGetProperty("groups", out _))
      .Select(u => u.GetProperty("groups").EnumerateArray().Select(g => g.GetString()).ToList())];

    Assert.All(SampleGroups.All, group => Assert.Contains(memberships, m => m.Contains("/" + group.Name) && !m.Contains("/scrinium-users")));
  }

  private static JsonElement ReadRealm()
  {
    using (JsonDocument realm = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "scrinium-realm.json"))))
    {
      return realm.RootElement.Clone();
    }
  }
}