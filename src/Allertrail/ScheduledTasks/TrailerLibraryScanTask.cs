using System.ComponentModel.Composition;
using Allertrail.Configuration;
using Allertrail.Services;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.Logging;

namespace Allertrail.ScheduledTasks;

/// <summary>
/// Jellyfin dashboard task that inventories the library and discovers TMDb trailer references.
/// </summary>
[Export(typeof(IScheduledTask))]
public sealed class TrailerLibraryScanTask(
    ILibraryManager libraryManager,
    ILogger<TrailerLibraryScanTask> logger) : IScheduledTask
{
    private const int HistoryLimit = 20;

    public string Name => "Allertrail library trailer scan";
    public string Key => "AllertrailLibraryTrailerScan";
    public string Description => "Checks movies and series for local trailers and discovers TMDb trailer references.";
    public string Category => "Allertrail";

    public async Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        var plugin = Plugin.Instance;
        var configuration = plugin?.Configuration;
        if (configuration is null || !configuration.Enabled)
        {
            logger.LogInformation("Allertrail scan skipped because the plugin is disabled.");
            progress.Report(100);
            return;
        }

        var entry = new TrailerScanHistoryEntry
        {
            CompletedAt = DateTimeOffset.UtcNow,
            Status = "Completed"
        };

        try
        {
            progress.Report(5);
            var scanner = new TrailerLibraryScanner(libraryManager);
            var inventory = scanner.Scan(configuration.IncludeMovies, configuration.IncludeSeries, cancellationToken);
            entry.TotalItems = inventory.TotalItems;
            entry.Movies = inventory.Movies;
            entry.Series = inventory.Series;
            entry.ItemsWithLocalTrailer = inventory.ItemsWithTrailer;
            entry.ItemsMissingLocalTrailer = inventory.ItemsMissingTrailer;
            progress.Report(35);

            logger.LogInformation(
                "Allertrail inventory complete. Total: {Total}; movies: {Movies}; series: {Series}; with local trailer: {WithTrailer}; missing local trailer: {MissingTrailer}.",
                inventory.TotalItems, inventory.Movies, inventory.Series, inventory.ItemsWithTrailer, inventory.ItemsMissingTrailer);

            if (string.IsNullOrWhiteSpace(configuration.TmdbApiKey))
            {
                configuration.DiscoveredTrailersJson = "[]";
                entry.Note = "TMDb discovery skipped: add a TMDb API Read Access Token in Allertrail settings.";
                logger.LogWarning("TMDb discovery skipped: configure a TMDb API Read Access Token in the Allertrail settings.");
                progress.Report(100);
                return;
            }

            using var httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            var provider = new TmdbTrailerProvider(httpClient);
            var discovery = new TrailerDiscoveryService(libraryManager, provider);
            var result = await discovery.DiscoverAsync(configuration, cancellationToken).ConfigureAwait(false);
            entry.TmdbLookups = result.TmdbLookups;
            entry.ItemsMissingTmdbId = result.ItemsMissingTmdbId;
            entry.ItemsWithHostedTrailerReferences = result.ItemsWithTrailerReferences;
            entry.HostedTrailerReferences = result.HostedTrailerReferences;
            configuration.DiscoveredTrailersJson = System.Text.Json.JsonSerializer.Serialize(result.DiscoveredTrailers.OrderByDescending(item => item.DiscoveredAt).Take(500).ToList());
            entry.Note = "TMDb returns hosted trailer links. No hosted videos were downloaded or copied.";
            progress.Report(100);

            logger.LogInformation(
                "Allertrail TMDb discovery complete. Items looked up: {ItemsLookedUp}; missing TMDb IDs: {MissingTmdbId}; requests: {Lookups}; items with hosted trailer references: {ItemsWithReferences}; hosted references found: {HostedReferences}. No hosted links were downloaded.",
                result.ItemsLookedUp, result.ItemsMissingTmdbId, result.TmdbLookups,
                result.ItemsWithTrailerReferences, result.HostedTrailerReferences);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            entry.Status = "Cancelled";
            entry.Note = "The scan was cancelled before completion.";
            throw;
        }
        catch (Exception ex)
        {
            entry.Status = "Failed";
            entry.Note = ex.Message;
            logger.LogError(ex, "Allertrail scan failed.");
            throw;
        }
        finally
        {
            SaveHistory(plugin, entry);
        }
    }

    private static void SaveHistory(Plugin? plugin, TrailerScanHistoryEntry entry)
    {
        if (plugin is null)
        {
            return;
        }

        var configuration = plugin.Configuration;
        configuration.ScanHistory ??= [];
        configuration.ScanHistory.Insert(0, entry);
        if (configuration.ScanHistory.Count > HistoryLimit)
        {
            configuration.ScanHistory.RemoveRange(HistoryLimit, configuration.ScanHistory.Count - HistoryLimit);
        }

        plugin.UpdateConfiguration(configuration);
    }

    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
    {
        var intervalHours = Math.Clamp(Plugin.Instance?.Configuration.ScanIntervalHours ?? 24, 1, 168);
        yield return new TaskTriggerInfo
        {
            Type = TaskTriggerInfoType.IntervalTrigger,
            IntervalTicks = TimeSpan.FromHours(intervalHours).Ticks
        };
    }
}
