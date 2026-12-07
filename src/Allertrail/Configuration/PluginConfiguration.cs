using MediaBrowser.Model.Plugins;

namespace Allertrail.Configuration;

/// <summary>
/// Persistent settings and recent scan history for Allertrail.
/// </summary>
public sealed class PluginConfiguration : BasePluginConfiguration
{
    public PluginConfiguration()
    {
        Enabled = true;
        ScanIntervalHours = 24;
        PreferredQuality = "1080p";
        FallbackQuality = "720p";
        IncludeMovies = true;
        IncludeSeries = true;
        ScanHistory = [];
    }

    public bool Enabled { get; set; }
    public string TmdbApiKey { get; set; } = string.Empty;
    public int ScanIntervalHours { get; set; }
    public string PreferredQuality { get; set; }
    public string FallbackQuality { get; set; }
    public bool IncludeMovies { get; set; }
    public bool IncludeSeries { get; set; }

    /// <summary>Most recent scan summaries, newest first, capped by the scan task.</summary>
    public List<TrailerScanHistoryEntry> ScanHistory { get; set; } = [];

    /// <summary>Latest discovered hosted trailer references, newest scan first.</summary>
    public string DiscoveredTrailersJson { get; set; } = "[]";

    /// <summary>JSON object mapping Jellyfin item IDs (N format) to administrator-authorized direct HTTPS video-file URLs.</summary>
    public string AuthorizedTrailerUrlsJson { get; set; } = "{}";
}

/// <summary>
/// Persisted summary of one Allertrail scan. Does not contain API credentials.
/// </summary>
public sealed class TrailerScanHistoryEntry
{
    public DateTimeOffset CompletedAt { get; set; }
    public string Status { get; set; } = "Completed";
    public int TotalItems { get; set; }
    public int Movies { get; set; }
    public int Series { get; set; }
    public int ItemsWithLocalTrailer { get; set; }
    public int ItemsMissingLocalTrailer { get; set; }
    public int TmdbLookups { get; set; }
    public int ItemsMissingTmdbId { get; set; }
    public int ItemsWithHostedTrailerReferences { get; set; }
    public int HostedTrailerReferences { get; set; }
    public int AutomaticTrailersDownloaded { get; set; }
    public int AutomaticDownloadAttempts { get; set; }
    public string Note { get; set; } = string.Empty;
}
