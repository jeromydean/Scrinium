namespace Scrinium.DocumentGenerator.Samples;

/// <summary>What a sample document is. The first twelve are business kinds, the rest medical.</summary>
public enum SampleKind
{
  /// <summary>An invoice.</summary>
  Invoice,

  /// <summary>A purchase order.</summary>
  PurchaseOrder,

  /// <summary>A delivery note.</summary>
  DeliveryNote,

  /// <summary>A service agreement.</summary>
  ServiceAgreement,

  /// <summary>Meeting minutes.</summary>
  MeetingMinutes,

  /// <summary>A project status report.</summary>
  StatusReport,

  /// <summary>A company policy.</summary>
  Policy,

  /// <summary>A business letter.</summary>
  Letter,

  /// <summary>A technical specification.</summary>
  TechnicalSpecification,

  /// <summary>An inspection report.</summary>
  InspectionReport,

  /// <summary>A price list.</summary>
  PriceList,

  /// <summary>A work log.</summary>
  WorkLog,

  /// <summary>A patient intake form.</summary>
  IntakeForm,

  /// <summary>A visit note.</summary>
  VisitNote,

  /// <summary>Lab results.</summary>
  LabResults,

  /// <summary>An imaging report.</summary>
  ImagingReport,

  /// <summary>A discharge summary.</summary>
  DischargeSummary,

  /// <summary>A referral letter.</summary>
  ReferralLetter,

  /// <summary>A prescription.</summary>
  Prescription,

  /// <summary>An insurance claim (explanation of benefits).</summary>
  InsuranceClaim,
}