namespace Scrinium.Core.Metadata;

/// <summary>
/// The payload of a <c>TagDefinitionChanged</c>, <c>DocumentTypeDefinitionChanged</c> or <c>StatusDefinitionChanged</c> event (POC-5): the entry,
/// what happened, and its values before and after (<c>null</c> before a create and after a delete).
/// </summary>
/// <param name="Id">The entry's id.</param>
/// <param name="Action">What happened.</param>
/// <param name="Old">The values before, or <c>null</c>.</param>
/// <param name="New">The values after, or <c>null</c>.</param>
public sealed record ListDefinitionChange(Guid Id, string Action, object? Old, object? New);