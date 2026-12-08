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
        AutomaticDownloadCursor = string.Empty;
    }

    public bool Enabled { get; set; }
    public string TmdbApiKey { get; set; } = string.Empty;
    public int ScanIntervalHours { get; set; }
    public string PreferredQuality { get; set; }
    public string FallbackQuality { get; set; }
    public bool IncludeMovies { get; set; }
    public bool IncludeSeries { get; set; }
    public string AutomaticDownloadCursor { get; set; } = string.Empty;

    public List<TrailerScanHistoryEntry> ScanHistory { get; set; } = [];
    public string DiscoveredTrailersJson { get; set; } = "[]";
}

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
    public string AutomaticDownloadDiagnostics { get; set; } = string.Empty;
    public string Note { get; set; } = string.Empty;
}
