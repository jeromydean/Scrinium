using System.Globalization;

namespace Scrinium.DocumentGenerator.Samples;

/// <summary>A synthetic patient: made-up name and birth date, and <c>SYN-</c> ids that can't be mistaken for real ones.</summary>
/// <param name="Id">The patient id, <c>SYN-MRN-</c> and six digits.</param>
/// <param name="FirstName">The first name.</param>
/// <param name="LastName">The last name.</param>
/// <param name="BirthDate">The birth date, 1940 to 2020.</param>
/// <param name="Sex">F or M.</param>
/// <param name="InsuranceId">The insurance member id, <c>SYN-INS-</c> and digits.</param>
public sealed record SamplePatient(string Id, string FirstName, string LastName, DateOnly BirthDate, string Sex, string InsuranceId)
{
  /// <summary>The first background patient's number; core patients are 1 to 12.</summary>
  public const int FirstBackgroundNumber = 100_000;

  /// <summary>The full name.</summary>
  public string Name => FirstName + " " + LastName;

  /// <summary>The patient id for patient number <paramref name="number"/>.</summary>
  public static string IdFor(int number) => "SYN-MRN-" + number.ToString("D6", CultureInfo.InvariantCulture);

  /// <summary>The fixed core patient <paramref name="index"/> (1 to 12).</summary>
  public static SamplePatient Core(int index)
  {
    CorePatient patient = SampleVocabulary.CorePatients[index - 1];
    return new SamplePatient(IdFor(index), patient.FirstName, patient.LastName, patient.BirthDate, patient.Sex, InsuranceFor(index));
  }

  /// <summary>A background patient with a generated name and birth date.</summary>
  public static SamplePatient Background(int seed, int number)
  {
    SampleFaker faker = new(seed, number, SampleFaker.PatientPurpose);
    string sex = faker.Chance(0.5) ? "F" : "M";
    DateTime birth = faker.Date(new DateTime(1940, 1, 1, 0, 0, 0, DateTimeKind.Utc), new DateTime(2020, 12, 31, 0, 0, 0, DateTimeKind.Utc));
    return new SamplePatient(IdFor(number), faker.FirstName(), faker.LastName(), DateOnly.FromDateTime(birth), sex, InsuranceFor(number));
  }

  private static string InsuranceFor(int number) => "SYN-INS-" + (7_000_000 + number).ToString(CultureInfo.InvariantCulture);
}