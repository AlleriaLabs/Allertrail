using Jellyfin.Data.Enums;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;

namespace Allertrail.Services;

/// <summary>
/// Inspects Jellyfin's indexed movie and series items for adjacent local trailer files.
/// This stage is read-only: it never changes media folders or metadata.
/// </summary>
public sealed class TrailerLibraryScanner(ILibraryManager libraryManager)
{
    private static readonly string[] TrailerExtensions = [".mp4", ".m4v", ".mkv", ".webm"];

    public TrailerLibraryScanResult Scan(bool includeMovies, bool includeSeries, CancellationToken cancellationToken)
    {
        var itemTypes = new List<BaseItemKind>();
        if (includeMovies)
        {
            itemTypes.Add(BaseItemKind.Movie);
        }

        if (includeSeries)
        {
            itemTypes.Add(BaseItemKind.Series);
        }

        if (itemTypes.Count == 0)
        {
            return new TrailerLibraryScanResult(0, 0, 0, 0, 0);
        }

        var items = libraryManager.GetItemList(new InternalItemsQuery
        {
            Recursive = true,
            IncludeItemTypes = itemTypes.ToArray()
        });

        var movies = 0;
        var series = 0;
        var withTrailer = 0;
        var missingTrailer = 0;

        foreach (var item in items)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (string.IsNullOrWhiteSpace(item.Path))
            {
                continue;
            }

            var isSeries = item is Series;
            if (!isSeries && item is not MediaBrowser.Controller.Entities.Movies.Movie)
            {
                continue;
            }

            if (isSeries)
            {
                series++;
            }
            else
            {
                movies++;
            }

            var folder = isSeries ? item.Path : Path.GetDirectoryName(item.Path);
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
            {
                missingTrailer++;
                continue;
            }

            var baseName = isSeries
                ? Path.GetFileName(Path.TrimEndingDirectorySeparator(folder))
                : Path.GetFileNameWithoutExtension(item.Path);

            var hasTrailer = TrailerExtensions.Any(extension =>
                File.Exists(Path.Combine(folder, $"{baseName}-trailer{extension}")));

            if (hasTrailer)
            {
                withTrailer++;
            }
            else
            {
                missingTrailer++;
            }
        }

        return new TrailerLibraryScanResult(movies + series, movies, series, withTrailer, missingTrailer);
    }
}

/// <summary>
/// Summary of one read-only library inventory pass.
/// </summary>
public sealed record TrailerLibraryScanResult(
    int TotalItems,
    int Movies,
    int Series,
    int ItemsWithTrailer,
    int ItemsMissingTrailer);