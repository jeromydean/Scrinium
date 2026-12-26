namespace Scrinium.DocumentGenerator.Samples;

/// <summary>
/// The statuses of the sample set, and the status, assignee and dates of each new bundle (WORK-1). Pure: the same seed,
/// document and day always give the same values. A date that the text states is that date: an invoice is due when it
/// says so, and an order when its delivery was requested. The others lie around the day of the run, so a demo always
/// has documents that are overdue, due today and due soon.
/// </summary>
public static class SampleWork
{
  /// <summary>The category of a status nobody has started on.</summary>
  public const string New = "new";

  /// <summary>The category of a status someone is working on.</summary>
  public const string InProgress = "in_progress";

  /// <summary>The category of a finished status.</summary>
  public const string Done = "done";

  /// <summary>The category of a called-off status.</summary>
  public const string Canceled = "canceled";

  /// <summary>The assignee name for the dev user <c>user</c>.</summary>
  public const string User = "user";

  /// <summary>The assignee name for the dev user <c>admin</c>.</summary>
  public const string Admin = "admin";

  /// <summary>How many days after its date an invoice says it is due.</summary>
  public const int InvoiceDueDays = 30;

  /// <summary>How many days after its date an order asks for the delivery.</summary>
  public const int OrderDueDays = 14;

  private const string Received = "Received";
  private const string InReview = "In review";
  private const string Approved = "Approved";
  private const string Waiting = "Waiting for information";
  private const string Signed = "Signed";
  private const string NeedsSignature = "Needs signature";
  private const string Rejected = "Rejected";

  // An open document whose printed due date is long past would only be a forgotten one, so most of them are closed.
  private const int LongPastDays = 45;
  private const double LongPastClosedShare = 0.95;
  private const double ClosedShare = 0.45;
  private const double CanceledShare = 0.12;
  private const double OpenAssignedShare = 0.75;
  private const double ClosedAssignedShare = 0.35;
  private const double GroupShare = 0.6;
  private const double UserShare = 0.6;

  // Documents whose type has no statuses can still be somebody's to look at.
  private const double AskShare = 0.06;
  private const int EarliestDue = -12;
  private const int LatestDue = 40;

  private static readonly Dictionary<string, IReadOnlyList<string>> StatusesByType = new(StringComparer.Ordinal)
  {
    ["Invoice"] = [Received, InReview, Approved, SampleLabels.Paid, Rejected],
    ["Order"] = ["Open", "Partly delivered", "Delivered", "Canceled"],
    ["Contract"] = ["Draft", InReview, "Out for signature", Signed, "Canceled"],
    ["Claim"] = [Received, InReview, Waiting, "Settled", Rejected],
  };

  /// <summary>Every status, once: the types share them.</summary>
  public static IReadOnlyList<SampleStatus> Statuses { get; } =
  [
    new(Received, New), new("Open", New), new("Draft", New),
    new(InReview, InProgress), new(Approved, InProgress), new("Partly delivered", InProgress), new("Out for signature", InProgress), new(Waiting, InProgress),
    new(SampleLabels.Paid, Done), new("Delivered", Done), new(Signed, Done), new("Settled", Done),
    new(Rejected, Canceled), new("Canceled", Canceled),
  ];

  /// <summary>The statuses of a document type in order, the starting one first; empty for a type without.</summary>
  public static IReadOnlyList<string> StatusesOf(string? typeName) =>
    typeName is not null && StatusesByType.TryGetValue(typeName, out IReadOnlyList<string>? names) ? names : [];

  /// <summary>The values of the bundle <paramref name="document"/> creates.</summary>
  /// <param name="seed">The set's seed.</param>
  /// <param name="document">The bundle's first document.</param>
  /// <param name="labels">Its labels; the values never contradict them.</param>
  /// <param name="today">The day of the run.</param>
  /// <exception cref="ArgumentNullException"><paramref name="document"/> or <paramref name="labels"/> is null.</exception>
  public static SampleWorkSet For(int seed, SampleDocument document, SampleLabelSet labels, DateOnly today)
  {
    ArgumentNullException.ThrowIfNull(document);
    ArgumentNullException.ThrowIfNull(labels);
    SampleFaker faker = new(seed, document.Number, SampleFaker.WorkPurpose);
    IReadOnlyList<string> names = StatusesOf(labels.TypeName);

    // Every value is drawn, used or not, so one rule's change doesn't move the others.
    int days = faker.Between(EarliestDue, LatestDue);
    int years = faker.Between(1, 3);
    bool ask = faker.Chance(AskShare);
    if (names.Count == 0)
    {
      return ask
        ? new SampleWorkSet(null, PersonOf(faker), document.Date, today.AddDays(days), null)
        : new SampleWorkSet(null, null, document.Date, null, null);
    }

    DateOnly due = document.Kind switch
    {
      SampleKind.Invoice => document.Date.AddDays(InvoiceDueDays),
      SampleKind.PurchaseOrder => document.Date.AddDays(OrderDueDays),
      _ => today.AddDays(days),
    };
    SampleStatus status = StatusOf(faker, names, labels, due < today.AddDays(-LongPastDays));
    string? assignee = faker.Chance(status.IsClosed ? ClosedAssignedShare : OpenAssignedShare) ? AssigneeOf(faker, labels) : null;
    DateOnly? expires = document.Kind == SampleKind.ServiceAgreement ? document.Date.AddYears(years) : null;
    return new SampleWorkSet(status.Name, assignee, document.Date, due, expires);
  }

  private static SampleStatus StatusOf(SampleFaker faker, IReadOnlyList<string> names, SampleLabelSet labels, bool longPast)
  {
    bool closed = faker.Chance(longPast ? LongPastClosedShare : ClosedShare);
    bool canceled = faker.Chance(CanceledShare);
    List<SampleStatus> all = [.. names.Select(name => Statuses.Single(s => s.Name == name))];
    if (labels.TagNames.Contains(SampleLabels.Paid))
    {
      return all.Single(s => s.Name == SampleLabels.Paid);
    }

    // Still to be paid or signed: whatever the date says, it isn't finished.
    bool mustBeOpen = labels.TagNames.Contains(SampleLabels.Unpaid) || labels.TagNames.Contains(NeedsSignature);
    string? only = !closed || mustBeOpen ? null : canceled ? Canceled : Done;
    return faker.Pick([.. all.Where(s => only is null ? !s.IsClosed : s.Category == only)]);
  }

  // A group only where one of its Access tags lets it change the document.
  private static string AssigneeOf(SampleFaker faker, SampleLabelSet labels)
  {
    string? group = SampleLabels.AccessTags.Where(t => labels.AccessTagNames.Contains(t.Name))
      .SelectMany(t => t.Grants)
      .FirstOrDefault(g => g.Level == SampleLabels.Write)?.Group.Name;
    return group is not null && faker.Chance(GroupShare) ? group : PersonOf(faker);
  }

  private static string PersonOf(SampleFaker faker) => faker.Chance(UserShare) ? User : Admin;
}