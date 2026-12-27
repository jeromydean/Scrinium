namespace Scrinium.Client.Health;

/// <summary>Processes that aren't running, waiting for the admin to confirm their removal (ADMIN-7).</summary>
/// <param name="InstanceIds">The instances to remove: those on screen when the admin asked.</param>
/// <param name="Question">What the page asks.</param>
public sealed record RemoveChoice(IReadOnlyList<string> InstanceIds, string Question)
{
  /// <summary>The choice of one row.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="row"/> is null.</exception>
  public static RemoveChoice One(ServiceRowItem row)
  {
    ArgumentNullException.ThrowIfNull(row);
    string question = $"Remove the {row.ServiceName} on {row.Instance.Host} from the list?";
    return new RemoveChoice(
      [row.Instance.InstanceId],
      row.IsSilent ? question + " It didn't say it was stopping, so it may have crashed." : question);
  }

  /// <summary>The choice of every row in <paramref name="rows"/>.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="rows"/> is null.</exception>
  public static RemoveChoice All(IReadOnlyList<ServiceRowItem> rows)
  {
    ArgumentNullException.ThrowIfNull(rows);
    if (rows.Count == 1)
    {
      return One(rows[0]);
    }

    string question = $"Remove {HealthText.Services(rows.Count)} that aren't running from the list?";
    int silent = rows.Count(r => r.IsSilent);
    string warning = silent switch
    {
      0 => string.Empty,
      1 => " 1 didn't say it was stopping, so it may have crashed.",
      _ => $" {silent} didn't say they were stopping, so they may have crashed.",
    };
    return new RemoveChoice(rows.Select(r => r.Instance.InstanceId).ToList(), question + warning);
  }
}