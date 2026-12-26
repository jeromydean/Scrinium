namespace Scrinium.DocumentGenerator.Samples;

/// <summary>
/// The document types, Tags and Access tags of the sample set (UI-23a), and which of them each new bundle gets. Pure:
/// the same seed and document always give the same labels, so a resumed or extended run fits the earlier one. They are
/// only for loading; an export doesn't have them.
/// </summary>
public static class SampleLabels
{
  /// <summary>The Tag only paid invoices get.</summary>
  public const string Paid = "Paid";

  /// <summary>The Tag only unpaid invoices get.</summary>
  public const string Unpaid = "Unpaid";

  /// <summary>The access level that lets a group change a document.</summary>
  public const string Write = "write";

  private const string InvoiceType = "Invoice";
  private const double UntypedShare = 0.10;
  private const double TaggedShare = 0.60;
  private const double SecondTagShare = 0.35;
  private const double RoutedShare = 0.55;
  private const double AuditShare = 0.25;
  private const string Read = "read";

  // How many of the tagged invoices say whether they are paid.
  private const double PaymentTagShare = 0.70;

  /// <summary>Every document type's name.</summary>
  public static IReadOnlyList<string> TypeNames { get; } =
    [InvoiceType, "Order", "Contract", "Correspondence", "Report", "Form", "Minutes and notes", "Policy",
      "Specification", "Price list", "Clinical note", "Test result", "Prescription", "Claim"];

  /// <summary>Every Tag.</summary>
  public static IReadOnlyList<SampleTag> Tags { get; } =
  [
    new("Urgent", "red"), new("Archive copy", "slate"), new("Needs signature", "purple"), new(Paid, "green"),
    new(Unpaid, "orange"), new("Confidential", "pink"), new("2026 review", "blue"), new("Follow-up", "amber"),
  ];

  /// <summary>
  /// Every Access tag. Each goes only on kinds its groups work with. A kind has at most one review tag, and the audit tag
  /// may come on top. Together they show each thing an Access tag can do: Write and Read grants, two groups on one tag,
  /// Read kept after a hand-off, a group that may add a tag, and a tag only people with Manage may remove.
  /// </summary>
  public static IReadOnlyList<SampleAccessTag> AccessTags { get; } =
  [
    new("Finance review", "teal", [new(SampleGroups.Finance, Write)], [], [SampleGroups.Finance],
      [SampleKind.Invoice, SampleKind.PurchaseOrder], RoutedShare),
    new("Engineering review", "indigo", [new(SampleGroups.Engineering, Write)], [], [SampleGroups.Engineering],
      [SampleKind.TechnicalSpecification, SampleKind.InspectionReport], RoutedShare),
    new("Contract review", "purple", [new(SampleGroups.Legal, Write), new(SampleGroups.Finance, Read)], [], [SampleGroups.Legal],
      [SampleKind.ServiceAgreement], RoutedShare),
    new("Clinical review", "green", [new(SampleGroups.Clinical, Write, KeepReadAfterHandOff: true)], [], [SampleGroups.Clinical],
      [SampleKind.VisitNote, SampleKind.LabResults, SampleKind.ImagingReport, SampleKind.DischargeSummary], RoutedShare),
    new("Claims processing", "orange", [new(SampleGroups.Claims, Write)], [SampleGroups.Clinical], [SampleGroups.Claims],
      [SampleKind.InsuranceClaim], RoutedShare),
    new("External audit", "slate", [new(SampleGroups.Auditors, Read)], [], [],
      [SampleKind.Invoice, SampleKind.ServiceAgreement, SampleKind.Policy], AuditShare),
  ];

  private static readonly string[] GeneralTags = [.. Tags.Select(t => t.Name).Where(name => name is not (Paid or Unpaid))];

  /// <summary>The labels of the bundle <paramref name="document"/> creates.</summary>
  /// <param name="seed">The set's seed.</param>
  /// <param name="document">The bundle's first document.</param>
  public static SampleLabelSet For(int seed, SampleDocument document)
  {
    ArgumentNullException.ThrowIfNull(document);
    SampleFaker faker = new(seed, document.Number, SampleFaker.LabelPurpose);
    string? type = faker.Chance(UntypedShare) ? null : TypeOf(document.Kind);
    List<string> tags = [];
    if (faker.Chance(TaggedShare))
    {
      int count = faker.Chance(SecondTagShare) ? 2 : 1;
      if (document.Kind == SampleKind.Invoice && faker.Chance(PaymentTagShare))
      {
        tags.Add(faker.Chance(0.5) ? Paid : Unpaid);
      }

      tags.AddRange(faker.PickSome(GeneralTags, count - tags.Count));
    }

    string[] accessTags = [.. AccessTags.Where(t => t.Kinds.Contains(document.Kind) && faker.Chance(t.Share)).Select(t => t.Name)];
    return new SampleLabelSet(type, tags, accessTags);
  }

  /// <summary>The document type of a kind.</summary>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="kind"/> is unknown.</exception>
  public static string TypeOf(SampleKind kind) => kind switch
  {
    SampleKind.Invoice => InvoiceType,
    SampleKind.PurchaseOrder or SampleKind.DeliveryNote => "Order",
    SampleKind.ServiceAgreement => "Contract",
    SampleKind.Letter or SampleKind.ReferralLetter => "Correspondence",
    SampleKind.StatusReport or SampleKind.InspectionReport => "Report",
    SampleKind.IntakeForm => "Form",
    SampleKind.MeetingMinutes or SampleKind.WorkLog => "Minutes and notes",
    SampleKind.Policy => "Policy",
    SampleKind.TechnicalSpecification => "Specification",
    SampleKind.PriceList => "Price list",
    SampleKind.VisitNote or SampleKind.DischargeSummary => "Clinical note",
    SampleKind.LabResults or SampleKind.ImagingReport => "Test result",
    SampleKind.Prescription => "Prescription",
    SampleKind.InsuranceClaim => "Claim",
    _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown sample kind."),
  };
}