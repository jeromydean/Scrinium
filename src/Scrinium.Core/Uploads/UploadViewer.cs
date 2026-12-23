using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Uploads;

/// <summary>Who is looking at uploads (API-2), and so which uploads they may see.</summary>
/// <param name="PrincipalId">The caller's principal: their own uploads are always visible to them, and <see cref="UploadListFilter.Mine"/> means these.</param>
/// <param name="Tokens">The caller's internal tokens: an upload is visible when its bundle grants one.</param>
/// <param name="SeesAll"><c>true</c> when the caller sees everyone's uploads (<c>uploads.view-all</c>), file names still hidden without Read.</param>
public sealed record UploadViewer(Identity PrincipalId, IReadOnlyList<string> Tokens, bool SeesAll = false);