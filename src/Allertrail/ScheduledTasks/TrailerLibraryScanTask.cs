using System.ComponentModel.Composition;
using Allertrail.Configuration;
using Allertrail.Services;
using Jellyfin.Data.Enums;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.Logging;

namespace Allertrail.ScheduledTasks;

/// <summary>
/// Inventories the Jellyfin library, discovers hosted references, and automatically
/// downloads matching trailers only from records carrying an approved open license.
/// </summary>
[Export(typeof(IScheduledTask))]
public sealed class TrailerLibraryScanTask(
    ILibraryManager libraryManager,
    ILogger<TrailerLibraryScanTask> logger) : IScheduledTask
{
    private const int HistoryLimit = 20;
    private const int MaximumAutomaticDownloadsPerScan = 10;
    private static readonly string[] TrailerExtensions = [".mp4", ".m4v", ".mkv", ".webm"];

    public string Name => "Allertrail library trailer scan";
    public string Key => "AllertrailLibraryTrailerScan";
    public string Description => "Scans movies and series, then automatically downloads matching trailers from approved open-license sources.";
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

        var entry = new TrailerScanHistoryEntry { CompletedAt = DateTimeOffset.UtcNow, Status = "Completed" };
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

            using var httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(45) };

            if (!string.IsNullOrWhiteSpace(configuration.TmdbApiKey))
            {
                var tmdbProvider = new TmdbTrailerProvider(httpClient);
                var discovery = new TrailerDiscoveryService(libraryManager, tmdbProvider);
                var result = await discovery.DiscoverAsync(configuration, cancellationToken).ConfigureAwait(false);
                entry.TmdbLookups = result.TmdbLookups;
                entry.ItemsMissingTmdbId = result.ItemsMissingTmdbId;
                entry.ItemsWithHostedTrailerReferences = result.ItemsWithTrailerReferences;
                entry.HostedTrailerReferences = result.HostedTrailerReferences;
                configuration.DiscoveredTrailersJson = System.Text.Json.JsonSerializer.Serialize(
                    result.DiscoveredTrailers.OrderByDescending(item => item.DiscoveredAt).Take(500).ToList());
                logger.LogInformation(
                    "Allertrail TMDb references: items looked up {ItemsLookedUp}; missing IDs {MissingTmdbId}; references {References}. Hosted links are not downloaded.",
                    result.ItemsLookedUp, result.ItemsMissingTmdbId, result.HostedTrailerReferences);
            }
            else
            {
                configuration.DiscoveredTrailersJson = "[]";
                entry.Note = "TMDb link discovery skipped because no API token is configured. Open-license automatic download still runs.";
            }

            progress.Report(45);
            var itemTypes = new List<BaseItemKind>();
            if (configuration.IncludeMovies) itemTypes.Add(BaseItemKind.Movie);
            if (configuration.IncludeSeries) itemTypes.Add(BaseItemKind.Series);

            var items = itemTypes.Count == 0
                ? []
                : libraryManager.GetItemList(new InternalItemsQuery
                {
                    Recursive = true,
                    IncludeItemTypes = itemTypes.ToArray()
                });

            var openLicenseProvider = new OpenLicenseTrailerProvider(httpClient);
            var trailerStore = new LocalTrailerStore(httpClient);
            var downloaded = 0;
            var attempted = 0;
            var processed = 0;
            foreach (var item in items)
            {
                cancellationToken.ThrowIfCancellationRequested();
                processed++;
                if (attempted >= MaximumAutomaticDownloadsPerScan) break;
                if (string.IsNullOrWhiteSpace(item.Path)) continue;

                var isSeries = item is Series;
                if (!isSeries && item is not MediaBrowser.Controller.Entities.Movies.Movie) continue;
                var folder = isSeries ? item.Path : Path.GetDirectoryName(item.Path);
                if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) continue;

                var baseName = isSeries
                    ? Path.GetFileName(Path.TrimEndingDirectorySeparator(folder))
                    : Path.GetFileNameWithoutExtension(item.Path);
                if (TrailerExtensions.Any(extension => File.Exists(Path.Combine(folder, $"{baseName}-trailer{extension}"))))
                    continue;

                try
                {
                    attempted++;
                    var match = await openLicenseProvider.FindAsync(item.Name ?? string.Empty, item.ProductionYear, cancellationToken)
                        .ConfigureAwait(false);
                    if (match is null) continue;

                    var downloadedPath = await trailerStore.DownloadAsync(new Uri(match.Url), folder, baseName, cancellationToken)
                        .ConfigureAwait(false);
                    downloaded++;
                    logger.LogInformation(
                        "Allertrail automatically downloaded open-license trailer for {Title} ({Year}) from Internet Archive. License: {License}; path: {Path}",
                        item.Name, item.ProductionYear, match.License, downloadedPath);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
                catch (Exception exception)
                {
                    logger.LogWarning(exception, "Allertrail automatic trailer download failed for {Title}.", item.Name);
                }

                progress.Report(45 + 55d * processed / Math.Max(items.Count, 1));
            }

            entry.AutomaticTrailersDownloaded = downloaded;
            entry.AutomaticDownloadAttempts = attempted;
            entry.ItemsWithLocalTrailer += downloaded;
            entry.ItemsMissingLocalTrailer = Math.Max(0, entry.ItemsMissingLocalTrailer - downloaded);
            entry.Note = string.Join(" ", new[]
            {
                entry.Note,
                $"Automatic open-license trailer downloads: {downloaded} saved; {attempted} items checked this run (maximum {MaximumAutomaticDownloadsPerScan}).",
                "Only exact-title Internet Archive records with an approved Creative Commons or public-domain license and a direct trailer video file are eligible."
            }.Where(value => !string.IsNullOrWhiteSpace(value)));

            logger.LogInformation(
                "Allertrail automatic download pass completed. Downloaded: {Downloaded}; checked: {Checked}; limit: {Limit}.",
                downloaded, attempted, MaximumAutomaticDownloadsPerScan);
            progress.Report(100);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            entry.Status = "Cancelled";
            entry.Note = "The scan was cancelled before completion.";
            throw;
        }
        catch (Exception exception)
        {
            entry.Status = "Failed";
            entry.Note = exception.Message;
            logger.LogError(exception, "Allertrail scan failed.");
            throw;
        }
        finally
        {
            SaveHistory(plugin, entry);
        }
    }

    private static void SaveHistory(Plugin? plugin, TrailerScanHistoryEntry entry)
    {
        if (plugin is null) return;
        var configuration = plugin.Configuration;
        configuration.ScanHistory ??= [];
        configuration.ScanHistory.Insert(0, entry);
        if (configuration.ScanHistory.Count > HistoryLimit)
            configuration.ScanHistory.RemoveRange(HistoryLimit, configuration.ScanHistory.Count - HistoryLimit);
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
