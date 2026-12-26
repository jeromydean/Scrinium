using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence.Repositories;

namespace Scrinium.Ingestion.Tests;

public sealed class PrincipalRepositoryTests : IDisposable
{
  private const string Issuer = "https://idp.example.test/realms/scrinium";
  private const string OtherIssuer = "https://other.example.test/realms/scrinium";

  private static readonly DateTimeOffset Start = new(2026, 12, 22, 9, 0, 0, TimeSpan.Zero);
  private static readonly PrincipalKind[] People = [PrincipalKind.User];
  private static readonly PrincipalKind[] PeopleAndGroups = [PrincipalKind.User, PrincipalKind.Group];

  private readonly SqliteTestDatabase _database = new();
  private readonly SequentialIdGenerator _ids = new();
  private readonly FakeTimeProvider _time = new(Start);
  private readonly PrincipalRepository _repository;

  public PrincipalRepositoryTests()
  {
    _repository = new PrincipalRepository(_database.Context, _ids, _time);
  }

  public void Dispose() => _database.Dispose();

  [Fact]
  public async Task ResolveUserAsync_FirstVisit_CreatesTheUser()
  {
    Principal user = await _repository.ResolveUserAsync(Issuer, "sub-1", "Ada", "ada@example.test", TestContext.Current.CancellationToken);

    Principal stored = await _database.Context.Principals.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
    Assert.Equal(SequentialIdGenerator.Expected(1), user.Id);
    Assert.Equal((user.Id, PrincipalKind.User, Issuer, "sub-1", "Ada", "ada@example.test", Start, Start), (stored.Id, stored.Kind, stored.Issuer, stored.ExternalId, stored.DisplayName, stored.Email, stored.CreatedAt, stored.LastSeenAt));
  }

  [Fact]
  public async Task ResolveUserAsync_LaterVisit_KeepsTheIdAndUpdatesNameEmailAndLastSeen()
  {
    Principal first = await _repository.ResolveUserAsync(Issuer, "sub-1", "Ada", "ada@example.test", TestContext.Current.CancellationToken);
    _time.Advance(TimeSpan.FromHours(1));

    Principal second = await _repository.ResolveUserAsync(Issuer, "sub-1", "Ada L.", "ada.l@example.test", TestContext.Current.CancellationToken);

    Principal stored = await _database.Context.Principals.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
    Assert.Equal(first.Id, second.Id);
    Assert.Equal(("Ada L.", "ada.l@example.test", Start, Start.AddHours(1)), (stored.DisplayName, stored.Email, stored.CreatedAt, stored.LastSeenAt));
  }

  [Fact]
  public async Task ResolveUserAsync_SameSubjectFromAnotherIssuer_IsAnotherUser()
  {
    Principal here = await _repository.ResolveUserAsync(Issuer, "sub-1", null, null, TestContext.Current.CancellationToken);

    Principal there = await _repository.ResolveUserAsync(OtherIssuer, "sub-1", null, null, TestContext.Current.CancellationToken);

    Assert.NotEqual(here.Id, there.Id);
  }

  [Fact]
  public async Task ResolveGroupAsync_SameExternalIdAsAUser_IsAnotherPrincipal()
  {
    Principal user = await _repository.ResolveUserAsync(Issuer, "same-id", null, null, TestContext.Current.CancellationToken);

    Principal group = await _repository.ResolveGroupAsync(Issuer, "same-id", null, TestContext.Current.CancellationToken);

    Assert.NotEqual(user.Id, group.Id);
    Assert.Equal(PrincipalKind.Group, group.Kind);
  }

  [Fact]
  public async Task ResolveGroupAsync_WithoutNameLater_KeepsTheKnownName()
  {
    await _repository.ResolveGroupAsync(Issuer, "g1", "engineering", TestContext.Current.CancellationToken);

    Principal group = await _repository.ResolveGroupAsync(Issuer, "g1", null, TestContext.Current.CancellationToken);

    Assert.Equal("engineering", group.DisplayName);
  }

  [Fact]
  public async Task ResolveRoleAsync_Twice_IsOneRoleWithoutIssuer()
  {
    Principal first = await _repository.ResolveRoleAsync("user", "User", TestContext.Current.CancellationToken);

    Principal second = await _repository.ResolveRoleAsync("user", "User", TestContext.Current.CancellationToken);

    Assert.Equal(first.Id, second.Id);
    Assert.Null(second.Issuer);
    Assert.Equal(1, await _database.Context.Principals.CountAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task ResolveServiceAsync_WithoutIssuer_IsFoundAgain()
  {
    Principal first = await _repository.ResolveServiceAsync(null, "scrinium-document-generator", "generator", TestContext.Current.CancellationToken);

    Principal second = await _repository.ResolveServiceAsync(null, "scrinium-document-generator", "generator", TestContext.Current.CancellationToken);

    Assert.Equal((first.Id, PrincipalKind.Service), (second.Id, second.Kind));
  }

  [Theory]
  [InlineData("", "sub")]
  [InlineData(Issuer, " ")]
  public async Task ResolveUserAsync_BlankIssuerOrSubject_ThrowsArgumentException(string issuer, string subject)
  {
    await Assert.ThrowsAnyAsync<ArgumentException>(() => _repository.ResolveUserAsync(issuer, subject, null, null, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task ReplaceMembershipsAsync_FirstTime_CreatesTheGroupsAndTheMemberships()
  {
    Principal user = await _repository.ResolveUserAsync(Issuer, "sub-1", null, null, TestContext.Current.CancellationToken);

    IReadOnlyList<Principal> groups = await _repository.ReplaceMembershipsAsync(user.Id, Issuer, MembershipSource.Claims, [new ExternalGroup("g1", "engineering"), new ExternalGroup("g2", null)], TestContext.Current.CancellationToken);

    Assert.Equal(["g1", "g2"], groups.Select(g => g.ExternalId));
    Assert.Equal(groups.Select(g => g.Id.Value).Order(), (await _repository.GetGroupIdsAsync(user.Id, TestContext.Current.CancellationToken)).Select(id => id.Value).Order());
    List<Membership> rows = await _database.Context.Memberships.AsNoTracking().ToListAsync(TestContext.Current.CancellationToken);
    Assert.All(rows, m => Assert.Equal((user.Id, MembershipSource.Claims, Start), (m.PrincipalId, m.Source, m.UpdatedAt)));
  }

  [Fact]
  public async Task ReplaceMembershipsAsync_NewList_ReplacesTheOldOneAndNeverAdds()
  {
    Principal user = await _repository.ResolveUserAsync(Issuer, "sub-1", null, null, TestContext.Current.CancellationToken);
    await _repository.ReplaceMembershipsAsync(user.Id, Issuer, MembershipSource.Claims, [new ExternalGroup("g1", null), new ExternalGroup("g2", null)], TestContext.Current.CancellationToken);

    IReadOnlyList<Principal> groups = await _repository.ReplaceMembershipsAsync(user.Id, Issuer, MembershipSource.Claims, [new ExternalGroup("g2", null), new ExternalGroup("g3", null)], TestContext.Current.CancellationToken);

    Assert.Equal(groups.Select(g => g.Id.Value).Order(), (await _repository.GetGroupIdsAsync(user.Id, TestContext.Current.CancellationToken)).Select(id => id.Value).Order());
    Assert.Equal(["g2", "g3"], groups.Select(g => g.ExternalId));
  }

  [Fact]
  public async Task ReplaceMembershipsAsync_EmptyList_RemovesEveryMembershipButKeepsTheGroups()
  {
    Principal user = await _repository.ResolveUserAsync(Issuer, "sub-1", null, null, TestContext.Current.CancellationToken);
    await _repository.ReplaceMembershipsAsync(user.Id, Issuer, MembershipSource.Claims, [new ExternalGroup("g1", null)], TestContext.Current.CancellationToken);

    await _repository.ReplaceMembershipsAsync(user.Id, Issuer, MembershipSource.Claims, [], TestContext.Current.CancellationToken);

    Assert.Empty(await _repository.GetGroupIdsAsync(user.Id, TestContext.Current.CancellationToken));
    Assert.Equal(1, await _database.Context.Principals.CountAsync(p => p.Kind == PrincipalKind.Group, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task ReplaceMembershipsAsync_RepeatedAndBlankIds_KeepsOneMembershipPerGroup()
  {
    Principal user = await _repository.ResolveUserAsync(Issuer, "sub-1", null, null, TestContext.Current.CancellationToken);

    IReadOnlyList<Principal> groups = await _repository.ReplaceMembershipsAsync(user.Id, Issuer, MembershipSource.Claims, [new ExternalGroup("g1", null), new ExternalGroup(" ", null), new ExternalGroup("g1", null)], TestContext.Current.CancellationToken);

    Assert.Single(groups);
    Assert.Single(await _repository.GetGroupIdsAsync(user.Id, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task ReplaceMembershipsAsync_OtherUser_IsLeftAlone()
  {
    Principal ada = await _repository.ResolveUserAsync(Issuer, "sub-1", null, null, TestContext.Current.CancellationToken);
    Principal bea = await _repository.ResolveUserAsync(Issuer, "sub-2", null, null, TestContext.Current.CancellationToken);
    await _repository.ReplaceMembershipsAsync(bea.Id, Issuer, MembershipSource.Claims, [new ExternalGroup("g1", null)], TestContext.Current.CancellationToken);

    await _repository.ReplaceMembershipsAsync(ada.Id, Issuer, MembershipSource.Claims, [], TestContext.Current.CancellationToken);

    Assert.Single(await _repository.GetGroupIdsAsync(bea.Id, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task GetGroupIdsForAsync_SeveralUsers_ReturnsEachOnesGroups()
  {
    Principal ada = await _repository.ResolveUserAsync(Issuer, "sub-1", null, null, TestContext.Current.CancellationToken);
    Principal bea = await _repository.ResolveUserAsync(Issuer, "sub-2", null, null, TestContext.Current.CancellationToken);
    IReadOnlyList<Principal> groups = await _repository.ReplaceMembershipsAsync(ada.Id, Issuer, MembershipSource.Claims, [new ExternalGroup("g1", null), new ExternalGroup("g2", null)], TestContext.Current.CancellationToken);

    IReadOnlyDictionary<Identity, IReadOnlyList<Identity>> found = await _repository.GetGroupIdsForAsync([ada.Id, bea.Id], TestContext.Current.CancellationToken);

    Assert.Equal(groups.Select(g => g.Id.Value).Order(), found[ada.Id].Select(g => g.Value).Order());
    Assert.Empty(found.GetValueOrDefault(bea.Id) ?? []);
  }

  [Fact]
  public async Task GetByIdsAsync_KnownAndUnknownIds_ReturnsTheKnownOnes()
  {
    Principal user = await _repository.ResolveUserAsync(Issuer, "sub-1", null, null, TestContext.Current.CancellationToken);

    IReadOnlyList<Principal> found = await _repository.GetByIdsAsync([user.Id, user.Id, Identity.FromGuid(Guid.NewGuid())], TestContext.Current.CancellationToken);

    Assert.Equal(user.Id, Assert.Single(found).Id);
    Assert.Empty(await _repository.GetByIdsAsync([], TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task SearchAsync_Query_MatchesNameEmailOrExternalIdOfTheWantedKindsIgnoringCase()
  {
    await _repository.ResolveUserAsync(Issuer, "sub-1", "Ada", "ada@example.test", TestContext.Current.CancellationToken);
    await _repository.ResolveUserAsync(Issuer, "sub-2", "Bea", "bea@example.test", TestContext.Current.CancellationToken);
    await _repository.ResolveGroupAsync(Issuer, "g-ada", "Ada's team", TestContext.Current.CancellationToken);
    await _repository.ResolveRoleAsync("ada-role", "Ada role", TestContext.Current.CancellationToken);

    IReadOnlyList<Principal> people = await _repository.SearchAsync("ADA", People, 10, TestContext.Current.CancellationToken);
    IReadOnlyList<Principal> both = await _repository.SearchAsync("ada", PeopleAndGroups, 10, TestContext.Current.CancellationToken);
    IReadOnlyList<Principal> byEmail = await _repository.SearchAsync("bea@", People, 10, TestContext.Current.CancellationToken);

    Assert.Equal(["Ada"], people.Select(p => p.DisplayName));
    Assert.Equal(["Ada", "Ada's team"], both.Select(p => p.DisplayName));
    Assert.Equal(["Bea"], byEmail.Select(p => p.DisplayName));
  }

  [Fact]
  public async Task SearchAsync_Wildcards_AreMatchedLiterally()
  {
    await _repository.ResolveUserAsync(Issuer, "sub-1", "50% off", null, TestContext.Current.CancellationToken);
    await _repository.ResolveUserAsync(Issuer, "sub-2", "500 off", null, TestContext.Current.CancellationToken);
    await _repository.ResolveUserAsync(Issuer, "sub-3", "a_b", null, TestContext.Current.CancellationToken);
    await _repository.ResolveUserAsync(Issuer, "sub-4", "axb", null, TestContext.Current.CancellationToken);

    Assert.Equal(["50% off"], (await _repository.SearchAsync("0%", People, 10, TestContext.Current.CancellationToken)).Select(p => p.DisplayName));
    Assert.Equal(["a_b"], (await _repository.SearchAsync("a_", People, 10, TestContext.Current.CancellationToken)).Select(p => p.DisplayName));
  }

  [Fact]
  public async Task SearchAsync_NoQuery_ListsByNameUpToTheLimit()
  {
    await _repository.ResolveUserAsync(Issuer, "sub-1", "Cy", null, TestContext.Current.CancellationToken);
    await _repository.ResolveUserAsync(Issuer, "sub-2", "Ada", null, TestContext.Current.CancellationToken);
    await _repository.ResolveUserAsync(Issuer, "sub-3", "Bea", null, TestContext.Current.CancellationToken);

    IReadOnlyList<Principal> found = await _repository.SearchAsync(null, People, 2, TestContext.Current.CancellationToken);

    Assert.Equal(["Ada", "Bea"], found.Select(p => p.DisplayName));
  }

  [Fact]
  public async Task SearchAsync_ZeroLimit_ThrowsArgumentOutOfRangeException()
  {
    await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => _repository.SearchAsync(null, People, 0, TestContext.Current.CancellationToken));
  }
}