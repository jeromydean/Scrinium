namespace Scrinium.Client.Home;

/// <summary>One stack of Home's chart (UI-23a): a document type, or what is left over.</summary>
/// <param name="TypeId">The document type; <c>null</c> for "Other" and for a chart without types.</param>
/// <param name="Name">The type's name, <see cref="WeeklyTypeChart.OtherName"/> or <see cref="WeeklyTypeChart.DocumentsName"/>.</param>
/// <param name="ColorSlot">Which of the chart's colours it has, 0 to 3; <c>null</c> for "Other".</param>
/// <param name="Values">How many documents were added in each column's period.</param>
public sealed record WeeklyTypeSeries(Guid? TypeId, string Name, int? ColorSlot, IReadOnlyList<long> Values);