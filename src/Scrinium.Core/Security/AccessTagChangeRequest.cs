using Scrinium.Core.Metadata;

namespace Scrinium.Core.Security;

/// <summary>One Access tag added to or removed from a document, as <see cref="AccessTagEffect"/> describes it.</summary>
/// <param name="Rule">The tag's grants and delegation.</param>
/// <param name="Change">Adding or removing it.</param>
public sealed record AccessTagChangeRequest(AccessTagRule Rule, TagChange Change);