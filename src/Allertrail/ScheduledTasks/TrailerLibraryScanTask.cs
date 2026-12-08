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
/// Inventories the Jellyfin library, discovers hosted references, and rotates
/// automatic open-license trailer checks across all missing library items.
/// </summary>
[Export(typeof(IScheduledTask))]
public sealed class TrailerLibraryScanTask(
    ILibraryManager libraryManager,
    ILogger<TrailerLibraryScanTask> logger) : IScheduledTask
{
    private const int HistoryLimit = 20;
    private const int MaximumAutomaticChecksPerScan = 10;
    private static readonly string[] TrailerExtensions = [".mp4", ".m4v", ".mkv", ".webm"];

    public string Name => "Allertrail library trailer scan";
    public string Key => "AllertrailLibraryTrailerScan";
    public string Description => "Scans movies and series, then checks the next batch of missing items for eligible open-license trailer files.";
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
                entry.Note = "TMDb link discovery skipped because no API token is configured.";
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

            var candidates = items
                .Where(item => item is Series || item is MediaBrowser.Controller.Entities.Movies.Movie)
                .Where(item => !string.IsNullOrWhiteSpace(item.Path))
                .Where(item => !HasLocalTrailer(item))
                .OrderBy(item => item.Id.ToString("N"), StringComparer.Ordinal)
                .ToArray();

            var cursor = configuration.AutomaticDownloadCursor ?? string.Empty;
            var startIndex = Array.FindIndex(candidates,
                item => string.CompareOrdinal(item.Id.ToString("N"), cursor) > 0);
            if (startIndex < 0) startIndex = 0;

            var hdTrailersProvider = new HdTrailersProvider(httpClient);
            var openLicenseProvider = new OpenLicenseTrailerProvider(httpClient);
            var trailerStore = new LocalTrailerStore(httpClient);
            var downloaded = 0;
            var attempted = 0;
            var outcomes = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            while (attempted < MaximumAutomaticChecksPerScan && attempted < candidates.Length)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var item = candidates[(startIndex + attempted) % candidates.Length];
                attempted++;
                configuration.AutomaticDownloadCursor = item.Id.ToString("N");

                try
                {
                    var isSeries = item is Series;
                    var folder = isSeries ? item.Path : Path.GetDirectoryName(item.Path);
                    if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
                    {
                        Increment(outcomes, "MediaFolderUnavailable");
                        continue;
                    }

                    var baseName = isSeries
                        ? Path.GetFileName(Path.TrimEndingDirectorySeparator(folder))
                        : Path.GetFileNameWithoutExtension(item.Path);
                    var savedFromHdTrailers = false;
                    if (item is MediaBrowser.Controller.Entities.Movies.Movie)
                    {
                        try
                        {
                            var hdSearch = await hdTrailersProvider.FindAsync(
                                item.Name ?? string.Empty,
                                configuration.PreferredQuality,
                                configuration.FallbackQuality,
                                cancellationToken).ConfigureAwait(false);
                            Increment(outcomes, "HDTrailers." + hdSearch.Status);

                            foreach (var candidate in hdSearch.Candidates)
                            {
                                try
                                {
                                    var hdPath = await trailerStore.DownloadAsync(
                                        new Uri(candidate.Url), folder, baseName, cancellationToken).ConfigureAwait(false);
                                    downloaded++;
                                    savedFromHdTrailers = true;
                                    logger.LogInformation(
                                        "Allertrail downloaded {Quality} trailer for {Title} from HD-Trailers.net. Path: {Path}",
                                        candidate.Quality, item.Name, hdPath);
                                    break;
                                }
                                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
                                catch (Exception exception)
                                {
                                    logger.LogWarning(exception,
                                        "HD-Trailers.net {Quality} download failed for {Title}; trying the next available source or quality.",
                                        candidate.Quality, item.Name);
                                }
                            }

                            if (hdSearch.Candidates.Count > 0 && !savedFromHdTrailers)
                                Increment(outcomes, "HDTrailers.DownloadFailed");
                        }
                        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
                        catch (Exception exception)
                        {
                            Increment(outcomes, "HDTrailers.ProviderError");
                            logger.LogWarning(exception,
                                "HD-Trailers.net lookup failed for {Title}; falling back to Internet Archive.",
                                item.Name);
                        }
                    }

                    if (savedFromHdTrailers) continue;

                    var search = await openLicenseProvider.FindAsync(
                        item.Name ?? string.Empty, item.ProductionYear, cancellationToken).ConfigureAwait(false);
                    Increment(outcomes, "InternetArchive." + search.Status);
                    if (search.Trailer is null) continue;

                    var downloadedPath = await trailerStore.DownloadAsync(
                        new Uri(search.Trailer.Url), folder, baseName, cancellationToken).ConfigureAwait(false);
                    downloaded++;
                    logger.LogInformation(
                        "Allertrail automatically downloaded open-license trailer for {Title} ({Year}) from Internet Archive. License: {License}; path: {Path}",
                        item.Name, item.ProductionYear, search.Trailer.License, downloadedPath);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
                catch (Exception exception)
                {
                    Increment(outcomes, "DownloadOrProviderError");
                    logger.LogWarning(exception, "Allertrail automatic trailer check failed for {Title}.", item.Name);
                }

                progress.Report(45 + 55d * attempted / Math.Max(Math.Min(candidates.Length, MaximumAutomaticChecksPerScan), 1));
            }

            entry.AutomaticTrailersDownloaded = downloaded;
            entry.AutomaticDownloadAttempts = attempted;
            entry.AutomaticDownloadDiagnostics = string.Join(", ", outcomes
                .OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => $"{pair.Key}: {pair.Value}"));
            entry.ItemsWithLocalTrailer += downloaded;
            entry.ItemsMissingLocalTrailer = Math.Max(0, entry.ItemsMissingLocalTrailer - downloaded);

            var nextBatch = candidates.Length == 0
                ? "No missing media items were eligible for checking."
                : $"Checked {attempted} of {candidates.Length} eligible missing items; the next scan resumes after the last checked title.";
            entry.Note = string.Join(" ", new[]
            {
                entry.Note,
                $"Automatic trailer checks: {downloaded} saved; {attempted} checked; {candidates.Length} missing items eligible; batch limit {MaximumAutomaticChecksPerScan}.",
                nextBatch,
                $"Results: {entry.AutomaticDownloadDiagnostics}."
            }.Where(value => !string.IsNullOrWhiteSpace(value)));

            logger.LogInformation(
                "Allertrail automatic pass completed. Downloaded {Downloaded}; checked {Checked}/{Eligible}; cursor {Cursor}; outcomes {Outcomes}.",
                downloaded, attempted, candidates.Length, configuration.AutomaticDownloadCursor, entry.AutomaticDownloadDiagnostics);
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

    private static bool HasLocalTrailer(BaseItem item)
    {
        var isSeries = item is Series;
        var folder = isSeries ? item.Path : Path.GetDirectoryName(item.Path);
        if (string.IsNullOrWhiteSpace(folder)) return false;
        var baseName = isSeries
            ? Path.GetFileName(Path.TrimEndingDirectorySeparator(folder))
            : Path.GetFileNameWithoutExtension(item.Path);
        return TrailerExtensions.Any(extension => File.Exists(Path.Combine(folder, $"{baseName}-trailer{extension}")));
    }

    private static void Increment(Dictionary<string, int> outcomes, string status)
        => outcomes[status] = outcomes.GetValueOrDefault(status) + 1;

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
