using Allertrail.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using Jellyfin.Data.Enums;

namespace Allertrail.Services;

/// <summary>
/// Looks up TMDb-hosted trailer references for library items that do not yet have a local trailer file.
/// It never downloads or modifies media files.
/// </summary>
public sealed class TrailerDiscoveryService(ILibraryManager libraryManager, TmdbTrailerProvider trailerProvider)
{
    private const int MaxLookupsPerScan = 50;
    private static readonly string[] TrailerExtensions = [".mp4", ".m4v", ".mkv", ".webm"];

    public async Task<TrailerDiscoveryResult> DiscoverAsync(
        PluginConfiguration configuration,
        CancellationToken cancellationToken)
    {
        var itemTypes = new List<BaseItemKind>();
        if (configuration.IncludeMovies) itemTypes.Add(BaseItemKind.Movie);
        if (configuration.IncludeSeries) itemTypes.Add(BaseItemKind.Series);
        if (itemTypes.Count == 0 || string.IsNullOrWhiteSpace(configuration.TmdbApiKey))
            return new TrailerDiscoveryResult(0, 0, 0, 0, 0, []);

        var items = libraryManager.GetItemList(new InternalItemsQuery
        {
            Recursive = true,
            IncludeItemTypes = itemTypes.ToArray()
        });

        var checkedItems = 0;
        var missingTmdbId = 0;
        var lookups = 0;
        var itemsWithReferences = 0;
        var hostedReferences = 0;
        var discovered = new List<DiscoveredTrailerEntry>();

        foreach (var item in items)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(item.Path) || HasLocalTrailer(item))
                continue;

            if (lookups >= MaxLookupsPerScan)
                break;

            if (!item.ProviderIds.TryGetValue("Tmdb", out var providerId)
                || !int.TryParse(providerId, out var tmdbId) || tmdbId <= 0)
            {
                missingTmdbId++;
                continue;
            }

            lookups++;
            checkedItems++;
            try
            {
                var candidates = item is Series
                    ? await trailerProvider.FindSeriesTrailersAsync(tmdbId, configuration.TmdbApiKey, cancellationToken).ConfigureAwait(false)
                    : item is MediaBrowser.Controller.Entities.Movies.Movie
                        ? await trailerProvider.FindMovieTrailersAsync(tmdbId, configuration.TmdbApiKey, cancellationToken).ConfigureAwait(false)
                        : [];

                if (candidates.Count > 0)
                {
                    itemsWithReferences++;
                    hostedReferences += candidates.Count;
                    discovered.Add(new DiscoveredTrailerEntry
                    {
                        MediaItemId = item.Id.ToString("N"),
                        MediaTitle = item.Name ?? "Untitled media",
                        MediaType = item is Series ? "Series" : "Movie",
                        TmdbId = tmdbId,
                        DiscoveredAt = DateTimeOffset.UtcNow,
                        Candidates = candidates.ToList()
                    });
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (HttpRequestException)
            {
                // A single unavailable TMDb request must not abort the whole library scan.
            }
            catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // Treat a per-request timeout as a failed lookup and continue.
            }

            // Keep requests comfortably paced and avoid hammering the public API.
            if (lookups < MaxLookupsPerScan)
                await Task.Delay(TimeSpan.FromMilliseconds(250), cancellationToken).ConfigureAwait(false);
        }

        return new TrailerDiscoveryResult(checkedItems, missingTmdbId, lookups, itemsWithReferences, hostedReferences, discovered);
    }

    private static bool HasLocalTrailer(BaseItem item)
    {
        var isSeries = item is Series;
        if (!isSeries && item is not MediaBrowser.Controller.Entities.Movies.Movie)
            return true;

        var folder = isSeries ? item.Path : Path.GetDirectoryName(item.Path);
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
            return false;

        var baseName = isSeries
            ? Path.GetFileName(Path.TrimEndingDirectorySeparator(folder))
            : Path.GetFileNameWithoutExtension(item.Path);

        return TrailerExtensions.Any(extension =>
            File.Exists(Path.Combine(folder, $"{baseName}-trailer{extension}")));
    }
}

public sealed record TrailerDiscoveryResult(
    int ItemsLookedUp,
    int ItemsMissingTmdbId,
    int TmdbLookups,
    int ItemsWithTrailerReferences,
    int HostedTrailerReferences,
    IReadOnlyList<DiscoveredTrailerEntry> DiscoveredTrailers);
