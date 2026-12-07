using MediaBrowser.Model.Plugins;

namespace Allertrail.Configuration;

/// <summary>
/// Persistent settings for Allertrail.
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
    }

    public bool Enabled { get; set; }
    public string TmdbApiKey { get; set; } = string.Empty;
    public int ScanIntervalHours { get; set; }
    public string PreferredQuality { get; set; }
    public string FallbackQuality { get; set; }
    public bool IncludeMovies { get; set; }
    public bool IncludeSeries { get; set; }
}