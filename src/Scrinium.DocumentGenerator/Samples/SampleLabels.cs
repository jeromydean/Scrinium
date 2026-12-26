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

  private const string InvoiceType = "Invoice";
  private const double UntypedShare = 0.10;
  private const double TaggedShare = 0.60;
  private const double SecondTagShare = 0.35;
  private const double RoutedShare = 0.15;

  // How many of the tagged invoices say whether they are paid.
  private const double PaymentTagShare = 0.70;

  /// <summary>Every document type's name.</summary>
  public static IReadOnlyList<string> TypeNames { get; } =
    [InvoiceType, "Order", "Contract", "Correspondence", "Report", "Form", "Minutes and notes", "Policy"];

  /// <summary>Every Tag.</summary>
  public static IReadOnlyList<SampleTag> Tags { get; } =
  [
    new("Urgent", "red"), new("Archive copy", "slate"), new("Needs signature", "purple"), new(Paid, "green"),
    new(Unpaid, "orange"), new("Confidential", "pink"), new("2026 review", "blue"), new("Follow-up", "amber"),
  ];

  /// <summary>Every Access tag.</summary>
  public static IReadOnlyList<SampleAccessTag> AccessTags { get; } =
  [
    new("Finance review", "teal", "finance", "0b1c4d2e-0000-4000-8000-000000000a04"),
    new("Engineering review", "indigo", "engineering", "0b1c4d2e-0000-4000-8000-000000000a03"),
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

    string[] accessTags = faker.Chance(RoutedShare) ? [faker.Pick(AccessTags).Name] : [];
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
    SampleKind.StatusReport or SampleKind.InspectionReport or SampleKind.TechnicalSpecification
      or SampleKind.ImagingReport or SampleKind.DischargeSummary or SampleKind.LabResults => "Report",
    SampleKind.IntakeForm or SampleKind.InsuranceClaim or SampleKind.Prescription => "Form",
    SampleKind.MeetingMinutes or SampleKind.WorkLog or SampleKind.VisitNote => "Minutes and notes",
    SampleKind.Policy or SampleKind.PriceList => "Policy",
    _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown sample kind."),
  };
}