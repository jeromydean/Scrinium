namespace Scrinium.Client.Api;

/// <summary>What creating a tag from a picker answers (POC-5, decision 11).</summary>
/// <param name="Tag">The new tag, or the existing one with that name (case ignored).</param>
/// <param name="AlreadyExisted"><c>true</c> when the server answered 409: a tag with that name exists (perhaps archived).</param>
public sealed record TagCreated(TagSummary Tag, bool AlreadyExisted);