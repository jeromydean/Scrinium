using System.Globalization;
using System.Text;
using Scrinium.Client.Api;

namespace Scrinium.Client.Account;

/// <summary>The words of "My account" (UI-33) that depend on the profile, in one place so they are tested once.</summary>
public static class AccountText
{
  /// <summary>"through a, b", or empty without groups.</summary>
  public static string Through(IReadOnlyList<string> groups)
  {
    ArgumentNullException.ThrowIfNull(groups);
    return groups.Count == 0 ? string.Empty : "through " + string.Join(", ", groups);
  }

  /// <summary>"Access last checked today at 14:32", or "… on 21 Dec 2026 at 14:32" for another day, in <paramref name="zone"/>.</summary>
  public static string Checked(DateTimeOffset checkedAt, DateTimeOffset now, TimeZoneInfo zone)
  {
    ArgumentNullException.ThrowIfNull(zone);
    DateTimeOffset local = TimeZoneInfo.ConvertTime(checkedAt, zone);
    string day = local.Date == TimeZoneInfo.ConvertTime(now, zone).Date
      ? "today"
      : "on " + local.ToString("d MMM yyyy", CultureInfo.InvariantCulture);
    return "Access last checked " + day + " at " + local.ToString("HH:mm", CultureInfo.InvariantCulture);
  }

  /// <summary>The roles to list: all but the User role, which everyone has and which grants nothing.</summary>
  public static IReadOnlyList<UserRole> ListedRoles(UserProfile profile)
  {
    ArgumentNullException.ThrowIfNull(profile);
    return profile.Roles.Where(r => r.Key != UserRole.EveryoneKey).ToList();
  }

  /// <summary>
  /// The plain text of Copy details, for an administrator: what the window shows, with the time in UTC, the principal
  /// id and the raw permission keys.
  /// </summary>
  public static string Details(UserProfile profile)
  {
    ArgumentNullException.ThrowIfNull(profile);
    StringBuilder text = new();
    text.AppendLine("Scrinium account");
    Line(text, "Name", profile.DisplayName);
    Line(text, "Email", profile.Email);
    Line(text, "Signed in through", profile.Provider);
    Line(text, "Principal id", profile.PrincipalId.ToString("D"));
    Line(text, "Groups", string.Join(", ", profile.Groups.Select(g => g.Name)));
    Line(text, "Roles", string.Join("; ", ListedRoles(profile).Select(r => r.Through.Count == 0 ? r.Name : r.Name + " (" + Through(r.Through) + ")")));
    Line(text, "Permissions", string.Join(", ", profile.Permissions));
    Line(text, "Access last checked", profile.AccessCheckedAt.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + " UTC");
    return text.ToString();
  }

  private static void Line(StringBuilder text, string label, string? value) =>
    text.Append(label).Append(": ").AppendLine(string.IsNullOrWhiteSpace(value) ? "none" : value);
}