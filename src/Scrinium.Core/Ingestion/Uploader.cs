using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Ingestion;

/// <summary>Who uploads a file, and who gets which level on a bundle the upload creates.</summary>
/// <param name="PrincipalId">The uploader (a user or a service): every sheet of the upload records it.</param>
/// <param name="Tokens">The uploader's internal tokens, checked for Write on an existing bundle the upload goes into.</param>
/// <param name="NewBundleEntries">The ACL of a bundle the upload creates. Never empty: a bundle nobody can see is never created.</param>
public sealed record Uploader(Identity PrincipalId, IReadOnlyList<string> Tokens, IReadOnlyList<AccessEntry> NewBundleEntries);