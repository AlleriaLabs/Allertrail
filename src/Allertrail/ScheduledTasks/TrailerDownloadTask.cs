using System.ComponentModel.Composition;
using System.Text.Json;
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
/// Downloads only direct HTTPS video-file URLs explicitly supplied by the server administrator.
/// Keys in the configuration map are Jellyfin item IDs in N format.
/// </summary>
[Export(typeof(IScheduledTask))]
public sealed class TrailerDownloadTask(
    ILibraryManager libraryManager,
    ILogger<TrailerDownloadTask> logger) : IScheduledTask
{
    public string Name => "Allertrail authorized trailer downloads";
    public string Key => "AllertrailAuthorizedTrailerDownloads";
    public string Description => "Downloads administrator-supplied direct HTTPS trailer files beside matching media.";
    public string Category => "Allertrail";

    public async Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        var configuration = Plugin.Instance?.Configuration;
        if (configuration is null || !configuration.Enabled)
        {
            progress.Report(100);
            return;
        }

        Dictionary<string, string>? mappings;
        try
        {
            mappings = JsonSerializer.Deserialize<Dictionary<string, string>>(
                configuration.AuthorizedTrailerUrlsJson,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        }
        catch (JsonException exception)
        {
            throw new InvalidOperationException("Authorized trailer URL mapping must be a valid JSON object.", exception);
        }

        if (mappings is null || mappings.Count == 0)
        {
            logger.LogInformation("Allertrail download skipped: no authorized direct trailer URLs are configured.");
            progress.Report(100);
            return;
        }

        var itemTypes = new List<BaseItemKind>();
        if (configuration.IncludeMovies) itemTypes.Add(BaseItemKind.Movie);
        if (configuration.IncludeSeries) itemTypes.Add(BaseItemKind.Series);
        if (itemTypes.Count == 0)
        {
            progress.Report(100);
            return;
        }

        var items = libraryManager.GetItemList(new InternalItemsQuery
        {
            Recursive = true,
            IncludeItemTypes = itemTypes.ToArray()
        });
        var byId = items.ToDictionary(item => item.Id.ToString("N"), StringComparer.OrdinalIgnoreCase);
        using var httpClient = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        var store = new LocalTrailerStore(httpClient);
        var completed = 0;
        var failed = 0;
        var skipped = 0;
        var processed = 0;

        foreach (var mapping in mappings)
        {
            cancellationToken.ThrowIfCancellationRequested();
            processed++;

            if (!Guid.TryParse(mapping.Key, out var itemId)
                || !byId.TryGetValue(itemId.ToString("N"), out var item)
                || string.IsNullOrWhiteSpace(item.Path))
            {
                skipped++;
                logger.LogWarning("Allertrail download mapping references an unknown media item ID: {ItemId}", mapping.Key);
                progress.Report(100d * processed / mappings.Count);
                continue;
            }

            var isSeries = item is Series;
            if (!isSeries && item is not MediaBrowser.Controller.Entities.Movies.Movie)
            {
                skipped++;
                progress.Report(100d * processed / mappings.Count);
                continue;
            }

            var folder = isSeries ? item.Path : Path.GetDirectoryName(item.Path);
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
            {
                skipped++;
                logger.LogWarning("Allertrail cannot access the media folder for {Title}", item.Name);
                progress.Report(100d * processed / mappings.Count);
                continue;
            }

            var baseName = isSeries
                ? Path.GetFileName(Path.TrimEndingDirectorySeparator(folder))
                : Path.GetFileNameWithoutExtension(item.Path);
            var existingTrailer = new[] { ".mp4", ".m4v", ".mkv", ".webm" }
                .Any(extension => File.Exists(Path.Combine(folder, $"{baseName}-trailer{extension}")));
            if (existingTrailer)
            {
                skipped++;
                progress.Report(100d * processed / mappings.Count);
                continue;
            }

            try
            {
                if (!Uri.TryCreate(mapping.Value, UriKind.Absolute, out var source))
                    throw new InvalidOperationException("Configured trailer URL is not a valid absolute URL.");

                var path = await store.DownloadAsync(source, folder, baseName, cancellationToken).ConfigureAwait(false);
                completed++;
                logger.LogInformation("Allertrail downloaded authorized trailer for {Title} to {Path}", item.Name, path);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                failed++;
                logger.LogWarning(exception, "Allertrail could not download trailer for {Title}", item.Name);
            }

            progress.Report(100d * processed / mappings.Count);
        }

        logger.LogInformation(
            "Allertrail authorized trailer downloads finished. Downloaded: {Downloaded}; failed: {Failed}; skipped: {Skipped}.",
            completed, failed, skipped);
    }

    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers() => [];
}
