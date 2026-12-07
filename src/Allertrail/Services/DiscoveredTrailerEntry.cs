namespace Allertrail.Services;

/// <summary>
/// A trailer reference discovered for a Jellyfin library item.
/// URLs point to hosted provider pages and are not local downloadable files.
/// </summary>
public sealed record DiscoveredTrailerEntry(
    string MediaItemId,
    string MediaTitle,
    string MediaType,
    int TmdbId,
    DateTimeOffset DiscoveredAt,
    IReadOnlyList<TrailerCandidate> Candidates);
