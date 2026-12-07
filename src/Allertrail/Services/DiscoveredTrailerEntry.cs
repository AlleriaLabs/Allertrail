namespace Allertrail.Services;

/// <summary>
/// XML-serializable trailer references discovered for a Jellyfin library item.
/// URLs point to hosted provider pages and are not local downloadable files.
/// </summary>
public sealed class DiscoveredTrailerEntry
{
    public string MediaItemId { get; set; } = string.Empty;
    public string MediaTitle { get; set; } = string.Empty;
    public string MediaType { get; set; } = string.Empty;
    public int TmdbId { get; set; }
    public DateTimeOffset DiscoveredAt { get; set; }
    public List<TrailerCandidate> Candidates { get; set; } = [];
}
