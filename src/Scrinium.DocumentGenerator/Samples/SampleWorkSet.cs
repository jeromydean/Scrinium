namespace Scrinium.DocumentGenerator.Samples;

/// <summary>What a sample document's new bundle gets for working with it (WORK-1; see <see cref="SampleWork"/>).</summary>
/// <param name="StatusName">Its status, or <c>null</c> for a type without statuses.</param>
/// <param name="Assignee">Who it is assigned to, or <c>null</c> for nobody.</param>
/// <param name="DocumentDate">The date in its text.</param>
/// <param name="DueDate">When someone must have acted, or <c>null</c>.</param>
/// <param name="ExpiresDate">When it stops being valid, or <c>null</c>.</param>
public sealed record SampleWorkSet(string? StatusName, string? Assignee, DateOnly DocumentDate, DateOnly? DueDate, DateOnly? ExpiresDate);