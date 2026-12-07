using System.Net.Http.Headers;
using System.Text.Json;

namespace Allertrail.Services;

/// <summary>
/// Discovers and ranks title-validated TMDb trailer references.
/// YouTube oEmbed metadata is used to reject mismatched videos and display uploader attribution.
/// Hosted videos are never downloaded by this provider.
/// </summary>
public sealed class TmdbTrailerProvider(HttpClient httpClient)
{
    private const string BaseAddress = "https://api.themoviedb.org/3/";

    private static readonly string[] LowValuePhrases =
    [
        "get tickets", "buy tickets", "in theaters", "in cinemas", "available on",
        "available november", "available december", "available january", "available february",
        "available march", "available april", "available may", "available june",
        "available july", "available august", "available september", "available october",
        "blu-ray", "blu ray", "combo pack", "hd digital", "home entertainment",
        "now on digital", "now playing", "promotion reel", "sneak peek",
        "behind the scenes", "making of", "featurette", "clip", "teaser clip",
        "tv spot", "commercial", "recap", "reaction"
    ];

    public Task<IReadOnlyList<TrailerCandidate>> FindMovieTrailersAsync(
        int tmdbId, string expectedTitle, string apiKey, CancellationToken cancellationToken = default)
        => FindAsync($"movie/{tmdbId}", "title", "original_title", expectedTitle, apiKey, cancellationToken);

    public Task<IReadOnlyList<TrailerCandidate>> FindSeriesTrailersAsync(
        int tmdbId, string expectedTitle, string apiKey, CancellationToken cancellationToken = default)
        => FindAsync($"tv/{tmdbId}", "name", "original_name", expectedTitle, apiKey, cancellationToken);

    private async Task<IReadOnlyList<TrailerCandidate>> FindAsync(
        string itemEndpoint, string primaryTitleField, string originalTitleField,
        string expectedTitle, string apiKey, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(apiKey);

        using var detailsRequest = CreateRequest($"{itemEndpoint}?language=en-US", apiKey);
        using var detailsResponse = await httpClient.SendAsync(
            detailsRequest, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        detailsResponse.EnsureSuccessStatusCode();
        await using var detailsStream = await detailsResponse.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var details = await JsonDocument.ParseAsync(detailsStream, cancellationToken: cancellationToken).ConfigureAwait(false);

        var metadataTitles = new[]
        {
            GetString(details.RootElement, primaryTitleField),
            GetString(details.RootElement, originalTitleField)
        }.Where(value => !string.IsNullOrWhiteSpace(value)).Cast<string>();

        if (!metadataTitles.Any(title => IsTitleMatch(expectedTitle, title)))
            return [];

        using var videosRequest = CreateRequest($"{itemEndpoint}/videos?language=en-US", apiKey);
        using var response = await httpClient.SendAsync(
            videosRequest, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (!document.RootElement.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array)
            return [];

        var candidates = new List<TrailerCandidate>();
        foreach (var item in results.EnumerateArray())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var site = GetString(item, "site");
            var key = GetString(item, "key");
            var type = GetString(item, "type");
            var name = GetString(item, "name") ?? "Trailer";
            if (string.IsNullOrWhiteSpace(site) || string.IsNullOrWhiteSpace(key)
                || !string.Equals(type, "Trailer", StringComparison.OrdinalIgnoreCase)
                || IsLowValuePromotion(name))
                continue;

            var isYoutube = site.Equals("YouTube", StringComparison.OrdinalIgnoreCase);
            var url = isYoutube
                ? $"https://www.youtube.com/watch?v={Uri.EscapeDataString(key)}"
                : site.Equals("Vimeo", StringComparison.OrdinalIgnoreCase)
                    ? $"https://vimeo.com/{Uri.EscapeDataString(key)}"
                    : string.Empty;
            if (url.Length == 0) continue;

            var candidate = new TrailerCandidate
            {
                Name = name,
                Site = site,
                Key = key,
                Url = url,
                Language = GetString(item, "iso_639_1"),
                Official = GetBooleanString(item, "official"),
                Size = null
            };

            if (isYoutube)
            {
                var verified = await VerifyYouTubeMetadataAsync(url, expectedTitle, cancellationToken).ConfigureAwait(false);
                if (verified is null) continue;
                candidate.VerifiedVideoTitle = verified.Value.Title;
                candidate.Uploader = verified.Value.Uploader;
                candidate.MetadataVerified = true;
            }

            candidates.Add(candidate);
        }

        return candidates
            .GroupBy(candidate => NormalizeTitle(candidate.Name), StringComparer.Ordinal)
            .Select(group => group
                .OrderByDescending(candidate => string.Equals(candidate.Official, "true", StringComparison.OrdinalIgnoreCase))
                .ThenByDescending(candidate => candidate.MetadataVerified)
                .ThenByDescending(candidate => TrailerNameScore(candidate.Name))
                .First())
            .OrderByDescending(candidate => string.Equals(candidate.Official, "true", StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(candidate => candidate.MetadataVerified)
            .ThenByDescending(candidate => TrailerNameScore(candidate.Name))
            .ThenBy(candidate => candidate.Name, StringComparer.OrdinalIgnoreCase)
            .Take(5)
            .ToArray();
    }

    private async Task<(string Title, string Uploader)?> VerifyYouTubeMetadataAsync(
        string videoUrl, string expectedTitle, CancellationToken cancellationToken)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(5));
            var endpoint = $"https://www.youtube.com/oembed?format=json&url={Uri.EscapeDataString(videoUrl)}";
            using var response = await httpClient.GetAsync(endpoint, timeout.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return null;

            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
            using var metadata = await JsonDocument.ParseAsync(stream, cancellationToken: timeout.Token).ConfigureAwait(false);
            var title = GetString(metadata.RootElement, "title");
            var uploader = GetString(metadata.RootElement, "author_name");
            if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(uploader)
                || !IsTitleMatch(expectedTitle, title))
                return null;

            return (title, uploader);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
        catch (HttpRequestException)
        {
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private HttpRequestMessage CreateRequest(string path, string apiKey)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, $"{BaseAddress}{path}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        return request;
    }

    private static bool IsTitleMatch(string libraryTitle, string metadataTitle)
    {
        var library = Tokenize(libraryTitle);
        var metadata = Tokenize(metadataTitle);
        if (library.Count == 0 || metadata.Count == 0) return false;
        var overlap = library.Intersect(metadata, StringComparer.Ordinal).Count();
        return overlap == library.Count && overlap == metadata.Count
            || (double)overlap / Math.Max(library.Count, metadata.Count) >= 0.6;
    }

    private static HashSet<string> Tokenize(string value)
        => NormalizeTitle(value).Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .ToHashSet(StringComparer.Ordinal);

    private static string NormalizeTitle(string value)
    {
        var chars = value.ToLowerInvariant().Select(ch => char.IsLetterOrDigit(ch) ? ch : ' ').ToArray();
        return string.Join(' ', new string(chars).Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    private static bool IsLowValuePromotion(string name)
    {
        var normalized = name.Trim().ToLowerInvariant();
        return LowValuePhrases.Any(phrase => normalized.Contains(phrase, StringComparison.Ordinal));
    }

    private static int TrailerNameScore(string name)
    {
        var normalized = name.ToLowerInvariant();
        var score = 0;
        if (normalized.Contains("final trailer", StringComparison.Ordinal)) score += 50;
        if (normalized.Contains("official trailer", StringComparison.Ordinal)) score += 40;
        if (normalized.Contains("trailer 2", StringComparison.Ordinal)) score += 30;
        if (normalized.Contains("trailer", StringComparison.Ordinal)) score += 20;
        if (normalized.Contains("teaser", StringComparison.Ordinal)) score += 5;
        if (normalized.Contains("fhd", StringComparison.Ordinal) || normalized.Contains("1080", StringComparison.Ordinal)) score += 2;
        return score;
    }

    private static string? GetString(JsonElement element, string property)
        => element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static string? GetBooleanString(JsonElement element, string property)
        => element.TryGetProperty(property, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? value.GetBoolean().ToString().ToLowerInvariant()
            : null;
}
