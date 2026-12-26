using System.Globalization;
using System.Text;
using Bogus;

namespace Scrinium.DocumentGenerator.Samples;

/// <summary>
/// Generated details for one part of the sample set (a document, a group, a patient, an author), from Bogus with a
/// seed derived from the set's seed, a number and a purpose. The same three values always give the same details:
/// nothing reads the clock (dates come from <see cref="Date"/> between fixed bounds, never from Bogus's own date
/// methods, and the Faker's own date reference is pinned to <see cref="ReferenceDate"/> as well) and nothing depends on the current culture. Names never use a core patient's last name.
/// </summary>
public sealed class SampleFaker
{
  /// <summary>The latest date any document carries; also the reference date of the whole set.</summary>
  public static readonly DateTime ReferenceDate = new(2026, 11, 30, 0, 0, 0, DateTimeKind.Utc);

  /// <summary>The earliest date any document carries.</summary>
  public static readonly DateTime EarliestDate = new(2023, 1, 1, 0, 0, 0, DateTimeKind.Utc);

  /// <summary>Seeds the details of one document.</summary>
  public const int DocumentPurpose = 1;

  /// <summary>Seeds a bundle group's shape (industry, kinds, uploader, patient).</summary>
  public const int GroupPurpose = 2;

  /// <summary>Seeds a background patient.</summary>
  public const int PatientPurpose = 3;

  /// <summary>Seeds an author of the author pool.</summary>
  public const int AuthorPurpose = 4;

  /// <summary>Seeds a clinic.</summary>
  public const int ClinicPurpose = 5;

  /// <summary>Seeds a clinician.</summary>
  public const int ClinicianPurpose = 6;

  /// <summary>Seeds the layout of a block of background documents (group sizes).</summary>
  public const int LayoutPurpose = 7;

  /// <summary>Seeds the parties, people and date a bundle group shares.</summary>
  public const int ContextPurpose = 8;

  /// <summary>Seeds the type and tags a new bundle gets when it is loaded (UI-23a).</summary>
  public const int LabelPurpose = 9;

  /// <summary>Seeds how far back a loaded document's upload date lies (UI-23a).</summary>
  public const int UploadDatePurpose = 10;

  /// <summary>Seeds whether a document carries a barcode, and which (ING-8). Its own, so the documents' text doesn't depend on it.</summary>
  public const int BarcodePurpose = 11;

  /// <summary>Seeds a bundle's status, assignee and dates (WORK-1).</summary>
  public const int WorkPurpose = 12;

  private static readonly HashSet<string> ReservedLastNames =
    new(SampleVocabulary.CorePatients.Select(p => p.LastName), StringComparer.OrdinalIgnoreCase);

  private readonly Faker _faker;

  /// <summary>Creates the details for (<paramref name="seed"/>, <paramref name="number"/>, <paramref name="purpose"/>).</summary>
  public SampleFaker(int seed, int number, int purpose)
  {
    _faker = new Faker("en") { Random = new Randomizer(SeedFor(seed, number, purpose)), DateTimeReference = ReferenceDate };
  }

  /// <summary>A non-negative seed mixed from the three values (SplitMix64 finalizer), the same on every machine.</summary>
  public static int SeedFor(int seed, int number, int purpose)
  {
    unchecked
    {
      ulong x = ((ulong)(uint)seed * 0x9E3779B97F4A7C15UL) ^ ((ulong)(uint)number * 0xBF58476D1CE4E5B9UL) ^ ((ulong)(uint)purpose * 0x94D049BB133111EBUL);
      x ^= x >> 30;
      x *= 0xBF58476D1CE4E5B9UL;
      x ^= x >> 27;
      x *= 0x94D049BB133111EBUL;
      x ^= x >> 31;
      return (int)(x & 0x7FFFFFFF);
    }
  }

  /// <summary>An integer from <paramref name="min"/> to <paramref name="max"/>, both included.</summary>
  public int Between(int min, int max) => _faker.Random.Int(min, max);

  /// <summary>True with probability <paramref name="probability"/>.</summary>
  public bool Chance(double probability) => _faker.Random.Double() < probability;

  /// <summary>One item of <paramref name="items"/>.</summary>
  public T Pick<T>(IReadOnlyList<T> items)
  {
    ArgumentNullException.ThrowIfNull(items);
    return items[_faker.Random.Int(0, items.Count - 1)];
  }

  /// <summary><paramref name="count"/> different items of <paramref name="items"/>, in a random order.</summary>
  public IReadOnlyList<T> PickSome<T>(IReadOnlyList<T> items, int count)
  {
    ArgumentNullException.ThrowIfNull(items);
    List<T> pool = [.. items];
    List<T> picked = [];
    for (int i = 0; i < count && pool.Count > 0; i++)
    {
      int index = _faker.Random.Int(0, pool.Count - 1);
      picked.Add(pool[index]);
      pool.RemoveAt(index);
    }

    return picked;
  }

  /// <summary>An amount from <paramref name="min"/> to <paramref name="max"/>, rounded to cents.</summary>
  public decimal Amount(decimal min, decimal max) => Math.Round(min + ((max - min) * (decimal)_faker.Random.Double()), 2);

  /// <summary>A day from <paramref name="from"/> to <paramref name="to"/> (whole days, UTC).</summary>
  public DateTime Date(DateTime from, DateTime to)
  {
    int days = (int)(to.Date - from.Date).TotalDays;
    return from.Date.AddDays(_faker.Random.Int(0, Math.Max(0, days)));
  }

  /// <summary>A first name.</summary>
  public string FirstName() => _faker.Name.FirstName();

  /// <summary>A last name that is never a core patient's.</summary>
  public string LastName()
  {
    string name = _faker.Name.LastName();
    while (ReservedLastNames.Contains(name))
    {
      name = _faker.Name.LastName();
    }

    return name;
  }

  /// <summary>A first and last name.</summary>
  public string FullName() => FirstName() + " " + LastName();

  /// <summary>A company name that holds no core patient's last name.</summary>
  public string Company()
  {
    string name = _faker.Company.CompanyName();
    while (ReservedLastNames.Any(last => name.Contains(last, StringComparison.OrdinalIgnoreCase)))
    {
      name = _faker.Company.CompanyName();
    }

    return name;
  }

  /// <summary>A street address line.</summary>
  public string StreetAddress() => _faker.Address.StreetAddress();

  /// <summary>A "City, ST 12345" line.</summary>
  public string CityLine() => _faker.Address.City() + ", " + _faker.Address.StateAbbr() + " " + _faker.Address.ZipCode("#####");

  /// <summary>A phone number.</summary>
  public string Phone() => _faker.Phone.PhoneNumber("(###) ###-####");

  /// <summary>An e-mail address at an <c>.example</c> domain (reserved, never real) made from the name and company.</summary>
  public static string Email(string person, string company) => Slug(person, '.') + "@" + Slug(company, '-') + ".example";

  /// <summary>A product name.</summary>
  public string Product() => _faker.Commerce.ProductName();

  /// <summary>A short business phrase (e.g. "streamline scalable supply-chains").</summary>
  public string BusinessPhrase() => _faker.Company.Bs();

  /// <summary>Lowercase ASCII letters and digits of <paramref name="text"/>, with <paramref name="separator"/> between words.</summary>
  public static string Slug(string text, char separator)
  {
    ArgumentNullException.ThrowIfNull(text);
    StringBuilder slug = new();
    bool pending = false;
    foreach (char c in text.Normalize(NormalizationForm.FormD))
    {
      if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
      {
        continue;
      }

      if (c is >= 'a' and <= 'z' or >= '0' and <= '9' || c is >= 'A' and <= 'Z')
      {
        if (pending && slug.Length > 0)
        {
          slug.Append(separator);
        }

        slug.Append(char.ToLowerInvariant(c));
        pending = false;
      }
      else
      {
        pending = true;
      }
    }

    return slug.ToString();
  }
}