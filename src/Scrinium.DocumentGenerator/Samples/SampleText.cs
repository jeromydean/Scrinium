using System.Globalization;
using System.Text;
using Scrinium.Ingestion.Rendering;

namespace Scrinium.DocumentGenerator.Samples;

/// <summary>
/// Writes the title and pages of a sample document of a given kind: a heading, the kind's header fields on the first
/// page, then body lines (prose wrapped to <see cref="SyntheticPdf.TextLineLength"/>, or tab-separated table rows)
/// until the page is full, and <see cref="SampleVocabulary.FooterLine"/> last on every page. Medical pages start with
/// <see cref="SampleVocabulary.MedicalBanner"/>. Pure: everything random comes from the given <see cref="SampleFaker"/>.
/// </summary>
public static class SampleText
{
  /// <summary>The most lines a text page gets before planted lines are added (a page fits <see cref="SyntheticPdf.TextLinesPerPage"/>).</summary>
  public const int MaxTextLines = 44;

  private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

  private static readonly string[] ClauseTitles =
  [
    "Scope of services", "Term", "Fees and payment", "Service levels", "Confidentiality", "Liability", "Termination", "Governing law",
    "Notices", "Subcontracting", "Insurance", "Change requests",
  ];

  private static readonly string[] InspectionAreas =
  [
    "Main entrance", "Loading dock", "Server room", "Kitchen", "Stairwell B", "Parking garage", "Roof access", "Storage room",
    "Fire exits", "Electrical panel", "First aid station", "Warehouse aisle 4",
  ];

  private static readonly string[] Units = ["each", "box of 10", "pack", "hour", "month"];

  private static readonly string[] Progress = ["on track", "complete", "slightly behind", "at risk"];

  private static readonly string[] Outcomes = ["Pass", "Pass", "Pass", "Needs attention"];

  private static readonly string[] Departments = ["Finance", "Operations", "Human Resources", "Facilities", "Information Technology", "Procurement"];

  private static readonly string[] Specialties = ["cardiology", "orthopedics", "dermatology", "endocrinology", "gastroenterology", "neurology"];

  /// <summary>The document's title.</summary>
  public static string Title(SampleKind kind, SampleContext context, string reference)
  {
    ArgumentNullException.ThrowIfNull(context);
    return kind switch
    {
      SampleKind.Invoice => "Invoice " + reference,
      SampleKind.PurchaseOrder => "Purchase Order " + reference,
      SampleKind.DeliveryNote => "Delivery Note " + reference,
      SampleKind.ServiceAgreement => "Service Agreement " + reference,
      SampleKind.MeetingMinutes => "Meeting Minutes " + context.Date.ToString("yyyy-MM-dd", Invariant),
      SampleKind.StatusReport => "Project Status Report " + reference,
      SampleKind.Policy => "Policy " + reference,
      SampleKind.Letter => "Letter to " + context.Customer,
      SampleKind.TechnicalSpecification => "Technical Specification " + reference,
      SampleKind.InspectionReport => "Inspection Report " + reference,
      SampleKind.PriceList => "Price List " + reference,
      SampleKind.WorkLog => "Work Log " + reference,
      SampleKind.IntakeForm => "Patient Intake Form",
      SampleKind.VisitNote => "Visit Note",
      SampleKind.LabResults => "Laboratory Results",
      SampleKind.ImagingReport => "Imaging Report",
      SampleKind.DischargeSummary => "Discharge Summary",
      SampleKind.ReferralLetter => "Referral Letter",
      SampleKind.Prescription => "Prescription",
      SampleKind.InsuranceClaim => "Explanation of Benefits",
      _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown kind."),
    };
  }

  /// <summary>Whether the kind's body is a table (tab-separated rows) rather than prose.</summary>
  public static bool IsTable(SampleKind kind) => kind is SampleKind.Invoice or SampleKind.PurchaseOrder or SampleKind.DeliveryNote
    or SampleKind.PriceList or SampleKind.WorkLog or SampleKind.LabResults or SampleKind.InsuranceClaim;

  /// <summary>Whether the kind is medical.</summary>
  public static bool IsMedical(SampleKind kind) => kind >= SampleKind.IntakeForm;

  /// <summary>Writes the pages of a document.</summary>
  /// <param name="kind">What the document is.</param>
  /// <param name="context">What its group shares.</param>
  /// <param name="reference">The document's own reference number.</param>
  /// <param name="date">The document's date.</param>
  /// <param name="pageCount">How many pages (sheets, slides) to write.</param>
  /// <param name="layout">The layout its format needs.</param>
  /// <param name="faker">The document's generated details.</param>
  public static IReadOnlyList<IReadOnlyList<string>> Pages(
    SampleKind kind, SampleContext context, string reference, DateTime date, int pageCount, SampleLayout layout, SampleFaker faker)
  {
    ArgumentNullException.ThrowIfNull(context);
    ArgumentNullException.ThrowIfNull(faker);
    ArgumentOutOfRangeException.ThrowIfLessThan(pageCount, 1);

    bool medical = IsMedical(kind);
    string title = Title(kind, context, reference);
    Totals totals = new();
    using (IEnumerator<string> body = Body(kind, context, date, layout, faker, totals).GetEnumerator())
    {
      List<IReadOnlyList<string>> pages = [];
      for (int page = 1; page <= pageCount; page++)
      {
        List<string> lines = [];
        if (medical)
        {
          lines.Add(SampleVocabulary.MedicalBanner);
        }

        lines.Add(SyntheticPdf.HeadingPrefix + (page == 1 ? title : title + " (continued)"));
        if (page == 1)
        {
          IReadOnlyList<(string Key, string Value)> header = Header(kind, context, reference, date);
          foreach ((string key, string value) in layout == SampleLayout.Slides ? header.Take(2) : header)
          {
            if (layout == SampleLayout.Sheet)
            {
              lines.Add(key + "\t" + value);
            }
            else
            {
              lines.AddRange(Wrap(key + ": " + value));
            }
          }
        }

        if (IsTable(kind) && layout != SampleLayout.Slides)
        {
          lines.Add(TableHeader(kind));
        }

        IReadOnlyList<string> closing = page == pageCount ? Closing(kind, context, layout, totals) : [];
        int wanted = layout switch
        {
          SampleLayout.Sheet => faker.Between(5, 16),
          SampleLayout.Slides => faker.Between(3, 6),
          _ => faker.Between(14, 32),
        };
        int room = layout == SampleLayout.Text ? MaxTextLines - lines.Count - closing.Count - 1 : wanted;
        for (int i = 0; i < Math.Min(wanted, room) && body.MoveNext(); i++)
        {
          lines.Add(body.Current);
        }

        // The closing totals are known only now, after the last page's rows.
        lines.AddRange(page == pageCount ? Closing(kind, context, layout, totals) : []);
        lines.Add(SampleVocabulary.FooterLine);
        pages.Add(lines);
      }

      return pages;
    }
  }

  /// <summary>Splits <paramref name="text"/> into lines of at most <paramref name="width"/> characters at spaces.</summary>
  public static IReadOnlyList<string> Wrap(string text, int width = SyntheticPdf.TextLineLength)
  {
    ArgumentNullException.ThrowIfNull(text);
    List<string> lines = [];
    StringBuilder line = new();
    foreach (string word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
    {
      if (line.Length > 0 && line.Length + 1 + word.Length > width)
      {
        lines.Add(line.ToString());
        line.Clear();
      }

      if (line.Length > 0)
      {
        line.Append(' ');
      }

      line.Append(word);
    }

    if (line.Length > 0)
    {
      lines.Add(line.ToString());
    }

    return lines;
  }

  /// <summary>Formats an amount as <c>1,234.50</c>.</summary>
  public static string Money(decimal amount) => amount.ToString("#,##0.00", Invariant);

  private static string Day(DateTime date) => date.ToString("yyyy-MM-dd", Invariant);

  private static string PatientLine(SamplePatient patient) =>
    patient.Name + "   MRN: " + patient.Id + "   DOB: " + patient.BirthDate.ToString("yyyy-MM-dd", Invariant);

  private static IReadOnlyList<(string Key, string Value)> Header(SampleKind kind, SampleContext c, string reference, DateTime date)
  {
    SamplePatient? p = c.Patient;
    return kind switch
    {
      SampleKind.Invoice =>
      [
        ("Invoice number", reference), ("Invoice date", Day(date)), ("Due date", Day(date.AddDays(30))), ("Order reference", c.GroupReference),
        ("From", c.Issuer + ", " + c.IssuerAddress + ", " + c.IssuerCity), ("Bill to", c.Customer + ", " + c.CustomerAddress + ", " + c.CustomerCity),
        ("Contact", c.Contact + " <" + c.ContactEmail + ">"),
      ],
      SampleKind.PurchaseOrder =>
      [
        ("Purchase order", reference), ("Order date", Day(date)), ("Vendor", c.Issuer + ", " + c.IssuerCity), ("Ship to", c.Customer + ", " + c.CustomerAddress + ", " + c.CustomerCity),
        ("Requested by", c.Contact), ("Requested delivery", Day(date.AddDays(14))), ("Order reference", c.GroupReference),
      ],
      SampleKind.DeliveryNote =>
      [
        ("Delivery note", reference), ("Ship date", Day(date)), ("Order reference", c.GroupReference), ("Shipped from", c.Issuer + ", " + c.IssuerCity),
        ("Delivered to", c.Customer + ", " + c.CustomerAddress + ", " + c.CustomerCity), ("Attention", c.Contact),
      ],
      SampleKind.ServiceAgreement =>
      [
        ("Agreement number", reference), ("Effective date", Day(date)), ("Provider", c.Issuer + ", " + c.IssuerAddress + ", " + c.IssuerCity),
        ("Client", c.Customer + ", " + c.CustomerAddress + ", " + c.CustomerCity), ("Prepared by", c.Author),
      ],
      SampleKind.MeetingMinutes =>
      [
        ("Date", Day(date)), ("Organization", c.Customer), ("Chair", c.Contact), ("Minutes taken by", c.Author), ("Reference", reference),
      ],
      SampleKind.StatusReport =>
      [
        ("Report", reference), ("Reporting period ending", Day(date)), ("Client", c.Customer), ("Project manager", c.Author), ("Contact", c.Contact),
      ],
      SampleKind.Policy =>
      [
        ("Policy number", reference), ("Organization", c.Issuer), ("Effective date", Day(date)), ("Next review", Day(date.AddYears(1))), ("Owner", c.Author),
      ],
      SampleKind.Letter =>
      [
        ("From", c.Issuer + ", " + c.IssuerAddress + ", " + c.IssuerCity), ("Date", Day(date)), ("To", c.Contact + ", " + c.Customer + ", " + c.CustomerAddress + ", " + c.CustomerCity),
        ("Our reference", reference),
      ],
      SampleKind.TechnicalSpecification =>
      [
        ("Document number", reference), ("Version", "1." + (date.Month % 7).ToString(Invariant)), ("Prepared for", c.Customer), ("Author", c.Author), ("Date", Day(date)),
      ],
      SampleKind.InspectionReport =>
      [
        ("Report number", reference), ("Site", c.Customer + ", " + c.CustomerAddress + ", " + c.CustomerCity), ("Inspector", c.Author + ", " + c.Issuer), ("Inspection date", Day(date)),
      ],
      SampleKind.PriceList =>
      [
        ("Price list", reference), ("Supplier", c.Issuer + ", " + c.IssuerCity), ("Valid from", Day(date)), ("Currency", "USD"), ("Questions", c.IssuerPhone),
      ],
      SampleKind.WorkLog =>
      [
        ("Log", reference), ("Site", c.Customer + ", " + c.CustomerCity), ("Week starting", Day(date)), ("Kept by", c.Author),
      ],
      SampleKind.IntakeForm =>
      [
        ("Clinic", c.Clinic + ", " + c.ClinicAddress + ", " + c.ClinicCity), ("Visit date", Day(date)), ("Patient", PatientLine(p!)), ("Sex", p!.Sex),
        ("Insurance member id", p.InsuranceId), ("Form", reference),
      ],
      SampleKind.VisitNote or SampleKind.DischargeSummary or SampleKind.ImagingReport or SampleKind.LabResults or SampleKind.Prescription =>
      [
        ("Clinic", c.Clinic + ", " + c.ClinicCity), ("Date", Day(date)), ("Patient", PatientLine(p!)), ("Clinician", c.Clinician), ("Document", reference),
      ],
      SampleKind.ReferralLetter =>
      [
        ("From", c.Clinician + ", " + c.Clinic + ", " + c.ClinicAddress + ", " + c.ClinicCity), ("Date", Day(date)), ("Patient", PatientLine(p!)), ("Our reference", reference),
      ],
      SampleKind.InsuranceClaim =>
      [
        ("Claim number", reference), ("Member", p!.Name + " (" + p.InsuranceId + ")"), ("Patient id", p.Id), ("Provider", c.Clinic + ", " + c.ClinicCity), ("Date of service", Day(date)),
      ],
      _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown kind."),
    };
  }

  private static string TableHeader(SampleKind kind) => kind switch
  {
    SampleKind.Invoice or SampleKind.PurchaseOrder => "Item\tQuantity\tUnit price\tAmount",
    SampleKind.DeliveryNote => "Item\tOrdered\tShipped\tPackages",
    SampleKind.PriceList => "Item\tArticle\tUnit\tPrice",
    SampleKind.WorkLog => "Date\tTime\tEntry\tBy",
    SampleKind.LabResults => "Test\tLOINC\tResult\tUnit\tReference range\tFlag",
    SampleKind.InsuranceClaim => "Code\tDescription\tBilled\tAllowed\tPaid",
    _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not a table kind."),
  };

  private static IEnumerable<string> Body(SampleKind kind, SampleContext c, DateTime date, SampleLayout layout, SampleFaker f, Totals totals)
  {
    bool slides = layout == SampleLayout.Slides;
    for (int n = 1; ; n++)
    {
      foreach (string line in Paragraph(kind, c, date, n, slides, f, totals))
      {
        yield return line;
      }
    }
  }

  // One step of a kind's body: a table row, or a paragraph wrapped into lines (followed by a blank line in text).
  private static IEnumerable<string> Paragraph(SampleKind kind, SampleContext c, DateTime date, int n, bool slides, SampleFaker f, Totals totals)
  {
    switch (kind)
    {
      case SampleKind.Invoice:
      case SampleKind.PurchaseOrder:
        {
          int quantity = f.Between(1, 40);
          decimal price = f.Amount(4m, 900m);
          decimal amount = quantity * price;
          totals.Sum += amount;
          string item = f.Chance(0.5) ? f.Product() : f.Pick(SampleVocabulary.Services);
          return [item + "\t" + quantity.ToString(Invariant) + "\t" + Money(price) + "\t" + Money(amount)];
        }

      case SampleKind.DeliveryNote:
        {
          int ordered = f.Between(1, 60);
          int shipped = f.Chance(0.85) ? ordered : f.Between(0, ordered);
          return [f.Product() + "\t" + ordered.ToString(Invariant) + "\t" + shipped.ToString(Invariant) + "\t" + f.Between(1, 6).ToString(Invariant)];
        }

      case SampleKind.PriceList:
        {
          string article = "ART-" + f.Between(10000, 99999).ToString(Invariant);
          return [f.Product() + "\t" + article + "\t" + f.Pick(Units) + "\t" + Money(f.Amount(2m, 2500m))];
        }

      case SampleKind.WorkLog:
        {
          DateTime day = date.AddDays(f.Between(0, 6));
          string time = f.Between(7, 17).ToString("D2", Invariant) + ":" + (f.Between(0, 3) * 15).ToString("D2", Invariant);
          return [Day(day) + "\t" + time + "\t" + f.Pick(SampleVocabulary.WorkLogEntries) + "\t" + Initials(c.Author)];
        }

      case SampleKind.LabResults:
        {
          // Each test once per draw, in a random order; a long report lists repeat draws.
          totals.LabOrder ??= f.PickSome(SampleVocabulary.LabTests, SampleVocabulary.LabTests.Count);
          int index = (n - 1) % totals.LabOrder.Count;
          LabTest test = totals.LabOrder[index];
          decimal span = test.High - test.Low;
          decimal value = Math.Round(test.Low - (span * 0.15m) + (span * 1.3m * f.Amount(0m, 1m)), test.High >= 100m ? 0 : 1);
          string flag = value > test.High ? "H" : value < test.Low ? "L" : string.Empty;
          string row = test.Name + "\t" + test.Loinc + "\t" + value.ToString(Invariant) + "\t" + test.Unit + "\t" + test.Low.ToString(Invariant) + "-" + test.High.ToString(Invariant) + "\t" + flag;
          return index == 0 && n > 1 ? ["Repeat draw " + ((n - 1) / totals.LabOrder.Count).ToString(Invariant), row] : [row];
        }

      case SampleKind.InsuranceClaim:
        {
          (string code, string description) = f.Pick(SampleVocabulary.Procedures);
          decimal billed = f.Amount(25m, 900m);
          decimal allowed = Math.Round(billed * f.Amount(0.4m, 0.9m), 2);
          decimal paid = Math.Round(allowed * 0.8m, 2);
          totals.Sum += allowed - paid;
          return [code + "\t" + description + "\t" + Money(billed) + "\t" + Money(allowed) + "\t" + Money(paid)];
        }

      default:
        return Prose(kind, c, date, n, slides, f);
    }
  }

  private static IEnumerable<string> Prose(SampleKind kind, SampleContext c, DateTime date, int n, bool slides, SampleFaker f)
  {
    string text = kind switch
    {
      SampleKind.ServiceAgreement => n.ToString(Invariant) + ". " + ClauseTitles[(n - 1) % ClauseTitles.Length] + ". " + c.Issuer + " will " + f.BusinessPhrase()
        + " for " + c.Customer + ". " + f.Pick(SampleVocabulary.BusinessSentences),
      SampleKind.MeetingMinutes => "Item " + n.ToString(Invariant) + ": " + f.Pick(SampleVocabulary.Topics) + ". " + f.FullName() + " reported that the team will "
        + f.BusinessPhrase() + ". Action: " + f.FirstName() + " to follow up by " + Day(date.AddDays(f.Between(5, 30))) + ".",
      SampleKind.StatusReport => (n % 3) switch
      {
        1 => "Milestone " + n.ToString(Invariant) + ": " + f.Product() + " rollout is " + f.Pick(Progress) + ".",
        2 => "Risk: the plan to " + f.BusinessPhrase() + " depends on the " + f.Pick(SampleVocabulary.Topics) + " workstream.",
        _ => "Next step: " + f.FullName() + " will " + f.BusinessPhrase() + " before " + Day(date.AddDays(f.Between(7, 45))) + ".",
      },
      SampleKind.Policy => "Section " + n.ToString(Invariant) + ". " + Capitalize(f.Pick(SampleVocabulary.Topics)) + ". " + f.Pick(SampleVocabulary.BusinessSentences) + " "
        + f.Pick(SampleVocabulary.BusinessSentences),
      SampleKind.Letter => n == 1
        ? "Dear " + c.Contact + ", thank you for your recent message about " + f.Pick(SampleVocabulary.Topics) + "."
        : "We would like to " + f.BusinessPhrase() + " together with your team. " + f.Pick(SampleVocabulary.BusinessSentences),
      SampleKind.TechnicalSpecification => "REQ-" + n.ToString("D3", Invariant) + ": The " + f.Product() + " module shall " + f.BusinessPhrase() + ". "
        + f.Pick(SampleVocabulary.BusinessSentences),
      SampleKind.InspectionReport => "Area " + n.ToString(Invariant) + " - " + InspectionAreas[(n - 1) % InspectionAreas.Length] + ": "
        + f.Pick(Outcomes) + ". " + f.Pick(SampleVocabulary.BusinessSentences),
      SampleKind.IntakeForm => (n % 5) switch
      {
        1 => "Reason for visit: " + f.Pick(SampleVocabulary.Complaints) + ".",
        2 => "Current medications: " + string.Join("; ", f.PickSome(SampleVocabulary.Drugs, f.Between(1, 3))) + ".",
        3 => "Past medical history: " + f.Pick(SampleVocabulary.IcdCodes).Description + ".",
        4 => "Emergency contact: " + f.FullName() + ", " + f.Phone() + ".",
        _ => f.Pick(SampleVocabulary.MedicalSentences),
      },
      SampleKind.VisitNote => VisitParagraph(n, f),
      SampleKind.ImagingReport => ImagingParagraph(n, c, f),
      SampleKind.DischargeSummary => (n % 4) switch
      {
        1 => "Diagnoses: " + IcdLine(f.Pick(SampleVocabulary.IcdCodes)) + "; " + IcdLine(f.Pick(SampleVocabulary.IcdCodes)) + ".",
        2 => "Hospital course: admitted on " + Day(date.AddDays(-f.Between(2, 6))) + ". " + f.Pick(SampleVocabulary.MedicalSentences),
        3 => "Discharge medications: " + string.Join("; ", f.PickSome(SampleVocabulary.Drugs, f.Between(1, 3))) + ".",
        _ => "Follow-up: " + f.Pick(SampleVocabulary.MedicalSentences),
      },
      SampleKind.ReferralLetter => n == 1
        ? "Dear Dr. " + f.LastName() + ", I am referring " + c.Patient!.Name + " to your " + f.Pick(Specialties) + " clinic for evaluation of "
          + f.Pick(SampleVocabulary.IcdCodes).Description.ToLowerInvariant() + "."
        : f.Pick(SampleVocabulary.MedicalSentences) + " " + f.Pick(SampleVocabulary.MedicalSentences),
      SampleKind.Prescription => "Rx: " + f.Pick(SampleVocabulary.Drugs) + ". Sig: " + f.Pick(SampleVocabulary.Directions) + " Quantity: "
        + (f.Between(1, 9) * 10).ToString(Invariant) + ". Refills: " + f.Between(0, 3).ToString(Invariant) + ".",
      _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not a prose kind."),
    };

    if (slides)
    {
      return ["- " + Truncate(text, 70)];
    }

    return [.. Wrap(text), string.Empty];
  }

  private static string VisitParagraph(int n, SampleFaker f) => (n % 4) switch
  {
    1 => "Subjective: patient presents for " + f.Pick(SampleVocabulary.Complaints) + ". " + f.Pick(SampleVocabulary.MedicalSentences),
    2 => "Objective: BP " + f.Between(108, 148).ToString(Invariant) + "/" + f.Between(66, 94).ToString(Invariant) + ", HR " + f.Between(58, 96).ToString(Invariant)
      + ", temperature " + (97.6m + (f.Between(0, 16) / 10m)).ToString(Invariant) + " F. " + f.Pick(SampleVocabulary.MedicalSentences),
    3 => "Assessment: " + IcdLine(f.Pick(SampleVocabulary.IcdCodes)) + ".",
    _ => "Plan: continue " + f.Pick(SampleVocabulary.Drugs) + ". " + f.Pick(SampleVocabulary.MedicalSentences),
  };

  private static string ImagingParagraph(int n, SampleContext c, SampleFaker f)
  {
    (string study, string finding, string impression) = f.Pick(SampleVocabulary.ImagingStudies);
    return (n % 4) switch
    {
      1 => "Study: " + study + ". Ordering clinician: " + c.Clinician + ".",
      2 => "Clinical indication: " + f.Pick(SampleVocabulary.Complaints) + ". Comparison: none available.",
      3 => "Findings: " + finding,
      _ => "Impression: " + impression,
    };
  }

  private static IReadOnlyList<string> Closing(SampleKind kind, SampleContext c, SampleLayout layout, Totals totals)
  {
    string separator = layout == SampleLayout.Sheet ? "\t" : ": ";
    return kind switch
    {
      SampleKind.Invoice when layout != SampleLayout.Slides =>
      [
        "Subtotal" + separator + Money(totals.Sum), "Tax (8.25%)" + separator + Money(Math.Round(totals.Sum * 0.0825m, 2)),
        "Total due" + separator + Money(totals.Sum + Math.Round(totals.Sum * 0.0825m, 2)),
      ],
      SampleKind.PurchaseOrder when layout != SampleLayout.Slides => ["Order total" + separator + Money(totals.Sum), "Authorized by" + separator + c.Author],
      SampleKind.DeliveryNote when layout != SampleLayout.Slides => ["Received by" + separator + "____________________"],
      SampleKind.InsuranceClaim when layout != SampleLayout.Slides => ["Patient responsibility" + separator + Money(totals.Sum)],
      SampleKind.Letter when layout == SampleLayout.Text => ["Sincerely,", c.Author, c.Issuer],
      SampleKind.ReferralLetter when layout == SampleLayout.Text => ["Kind regards,", c.Clinician, c.Clinic],
      SampleKind.ServiceAgreement when layout == SampleLayout.Text => ["Signed for " + c.Issuer + ": ____________", "Signed for " + c.Customer + ": ____________"],
      _ => [],
    };
  }

  private static string IcdLine((string Code, string Description) icd) => icd.Code + " " + icd.Description;

  private static string Initials(string name) => string.Concat(name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(part => char.ToUpperInvariant(part[0])));

  private static string Capitalize(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

  private static string Truncate(string text, int length) => text.Length <= length ? text : text[..text.LastIndexOf(' ', length)] + " ...";

  // The running sum of a table's amounts, for the closing totals.
  private sealed class Totals
  {
    public decimal Sum { get; set; }

    // A lab report's tests in the order it lists them.
    public IReadOnlyList<LabTest>? LabOrder { get; set; }
  }
}